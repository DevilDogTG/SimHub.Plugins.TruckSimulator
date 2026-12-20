using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// Serves the wheel data (<see cref="WheelData"/>) to tools on this PC: <c>GET http://127.0.0.1:&lt;port&gt;/wheel</c>
/// answers one JSON object (docs/adr/ADR-0016, wheel data for tools). Loopback only, read only, one answer per connection.
/// A plain socket listener, so no URL reservation (<c>netsh http add urlacl</c>) or administrator rights are needed.
/// </summary>
/// <param name="json">Builds the JSON for one request, on the listener's thread.</param>
/// <param name="log">Receives a line when the server starts, stops or cannot start.</param>
public sealed class WheelDataServer(
    Func<string> json,
    Action<string> log) : IDisposable
{
    /// <summary>The port of a new install: next to WebDevices' 8890, before Navigation Dash's 8893.</summary>
    public const int DefaultPort = 8891;

    /// <summary>The path the JSON is served at (<c>/</c> serves it too).</summary>
    public const string Path = "/wheel";

    private const int MaxRequestBytes = 8192;
    private static readonly TimeSpan _ioTimeout = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private TcpListener? _listener;

    /// <summary>Gets the port it listens on; 0 when stopped.</summary>
    public int Port
    {
        get
        {
            lock (_gate)
            {
                return _listener is { } listener ? ((IPEndPoint)listener.LocalEndpoint).Port : 0;
            }
        }
    }

    /// <summary>
    /// Starts listening on <c>127.0.0.1:</c><paramref name="port"/>, after stopping any earlier listener.
    /// </summary>
    /// <param name="port">The port; 0 for any free one (tests).</param>
    /// <returns><see langword="false"/> when the port could not be opened (in use); the log says why.</returns>
    public bool Start(int port)
    {
        Stop();
        var listener = new TcpListener(IPAddress.Loopback, port);
        try
        {
            listener.Start();
        }
        catch (SocketException ex)
        {
            log($"wheel data: could not listen on 127.0.0.1:{port}: {ex.Message}");
            return false;
        }

        lock (_gate)
        {
            _listener = listener;
        }

        var bound = ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(() => Accept(listener)) { IsBackground = true, Name = "DevDogs.TruckSimulator wheel data" }.Start();
        log($"wheel data: serving http://127.0.0.1:{bound}{Path}");
        return true;
    }

    /// <summary>Stops listening; nothing when stopped.</summary>
    public void Stop()
    {
        TcpListener? listener;
        lock (_gate)
        {
            listener = _listener;
            _listener = null;
        }

        if (listener is not null)
        {
            listener.Stop();
            log("wheel data: stopped");
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>
    /// Builds the answer to a request: the JSON for <c>GET /wheel</c> or <c>GET /</c> (with or without a query), 404 for any
    /// other path, 405 for any other method, 400 for something that is not an HTTP request.
    /// </summary>
    /// <param name="request">The request's head.</param>
    /// <param name="json">Builds the JSON.</param>
    /// <returns>The whole response.</returns>
    internal static byte[] Respond(
        string request,
        Func<string> json)
    {
        var line = request.Split(['\r', '\n'], 2)[0];
        var parts = line.Split(' ');
        if (parts.Length < 3 || !parts[2].StartsWith("HTTP/", StringComparison.Ordinal))
        {
            return Response("400 Bad Request", "text/plain", "bad request\n", true);
        }

        var head = string.Equals(parts[0], "HEAD", StringComparison.Ordinal);
        if (!head && !string.Equals(parts[0], "GET", StringComparison.Ordinal))
        {
            return Response("405 Method Not Allowed", "text/plain", "GET only\n", true);
        }

        var path = parts[1].Split('?')[0];
        if (path != "/" && path != Path && path != Path + "/")
        {
            return Response("404 Not Found", "text/plain", $"not found: try {Path}\n", !head);
        }

        string body;
        try
        {
            body = json();
        }
        catch (Exception ex)
        {
            return Response("500 Internal Server Error", "text/plain", ex.Message + "\n", !head);
        }

        return Response("200 OK", "application/json; charset=utf-8", body, !head);
    }

    private static byte[] Response(
        string status,
        string contentType,
        string body,
        bool withBody)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var headers = $"HTTP/1.1 {status}\r\nContent-Type: {contentType}\r\nContent-Length: {bytes.Length}\r\n"
            + "Cache-Control: no-store\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n";
        var head = Encoding.ASCII.GetBytes(headers);
        if (!withBody)
        {
            return head;
        }

        var all = new byte[head.Length + bytes.Length];
        Buffer.BlockCopy(head, 0, all, 0, head.Length);
        Buffer.BlockCopy(bytes, 0, all, head.Length, bytes.Length);
        return all;
    }

    private void Accept(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = listener.AcceptTcpClient();
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                return; // stopped
            }

            Task.Run(() => Serve(client));
        }
    }

    private void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = (int)_ioTimeout.TotalMilliseconds;
                client.SendTimeout = (int)_ioTimeout.TotalMilliseconds;
                var stream = client.GetStream();
                var request = ReadHead(stream);
                if (request.Length == 0)
                {
                    return;
                }

                var response = Respond(request, json);
                stream.Write(response, 0, response.Length);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // The tool went away; nothing to answer.
            }
        }
    }

    private static string ReadHead(Stream stream)
    {
        var buffer = new byte[MaxRequestBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = stream.Read(buffer, length, buffer.Length - length);
            if (read == 0)
            {
                break;
            }

            length += read;
            if (Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n"))
            {
                break;
            }
        }

        return Encoding.ASCII.GetString(buffer, 0, length);
    }
}
