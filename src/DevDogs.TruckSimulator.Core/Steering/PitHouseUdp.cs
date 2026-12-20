using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// A wheel base's steering lock as its controller reports it, in degrees lock to lock.
/// </summary>
/// <param name="MaximumAngle">The base's maximum angle (<c>MotGetSteer_MaximumAngle</c>).</param>
/// <param name="LimitAngle">The game's angle limit (<c>MotGetSteer_LimitAngle</c>).</param>
public sealed record SteeringLockReading(
    int MaximumAngle,
    int LimitAngle)
{
    /// <summary>
    /// Tells whether both angles are <paramref name="degrees"/>, give or take a degree: AZOM keeps half-degrees, so an
    /// odd lock reads back one lower.
    /// </summary>
    /// <param name="degrees">The lock to compare with.</param>
    /// <returns><see langword="true"/> when the base is at that lock.</returns>
    public bool Is(int degrees) => Math.Abs(MaximumAngle - degrees) <= 1 && Math.Abs(LimitAngle - degrees) <= 1;
}

/// <summary>
/// Sets and reads a wheel base's steering lock.
/// </summary>
public interface ISteeringLockClient
{
    /// <summary>
    /// Asks for a steering lock. Fire and forget: nothing says it arrived.
    /// </summary>
    /// <param name="degrees">The lock, lock to lock, in whole degrees.</param>
    void Write(int degrees);

    /// <summary>
    /// Reads the base's steering lock.
    /// </summary>
    /// <param name="timeout">How long to wait for the answer.</param>
    /// <returns>The lock, or <see langword="null"/> when nothing answered in time.</returns>
    SteeringLockReading? Read(TimeSpan timeout);
}

/// <summary>
/// The packets of the PitHouse-compatible UDP control that MOZA Pit House and the AZOM SimHub plugin serve on
/// <c>127.0.0.1:40288</c> (docs/adr/ADR-0016): CBOR maps of a <c>Head</c> and a <c>Payload</c>.
/// </summary>
public static class PitHouseUdp
{
    /// <summary>The port the control listens on.</summary>
    public const int Port = 40288;

    /// <summary>The setting that sets the base's maximum angle.</summary>
    public const string SetMaximumAngle = "MotSetSteer_MaximumAngle";

    /// <summary>The setting that sets the game's angle limit.</summary>
    public const string SetLimitAngle = "MotSetSteer_LimitAngle";

    /// <summary>The setting that reads the base's maximum angle.</summary>
    public const string GetMaximumAngle = "MotGetSteer_MaximumAngle";

    /// <summary>The setting that reads the game's angle limit.</summary>
    public const string GetLimitAngle = "MotGetSteer_LimitAngle";

    /// <summary>
    /// Builds the write packet (PacketId 3) that sets both the maximum angle and the limit to <paramref name="degrees"/>.
    /// </summary>
    /// <param name="degrees">The lock, lock to lock, in whole degrees.</param>
    /// <returns>The packet.</returns>
    public static byte[] WritePacket(int degrees) => new CborWriter()
        .Map(2)
        .Text("Head").Map(2)
        .Text("PacketId").Int(3)
        .Text("Version").Text("1.0.0")
        .Text("Payload").Map(2)
        .Text(SetMaximumAngle).Int(degrees)
        .Text(SetLimitAngle).Int(degrees)
        .ToArray();

    /// <summary>
    /// Builds the read packet (PacketId 4) that asks for both angles, answered to <c>127.0.0.1:</c><paramref name="replyPort"/>.
    /// </summary>
    /// <param name="replyPort">The local UDP port the answer goes to.</param>
    /// <returns>The packet.</returns>
    public static byte[] ReadPacket(int replyPort) => new CborWriter()
        .Map(2)
        .Text("Head").Map(3)
        .Text("PacketId").Int(4)
        .Text("Version").Text("1.0.4")
        .Text("ReplyPort").Int(replyPort)
        .Text("Payload").Array(2)
        .Text(GetMaximumAngle)
        .Text(GetLimitAngle)
        .ToArray();

    /// <summary>
    /// Reads the steering lock from a read packet's answer.
    /// </summary>
    /// <param name="data">The datagram.</param>
    /// <param name="length">The datagram's length.</param>
    /// <returns>
    /// The lock; <see langword="null"/> when the datagram is not an answer with a maximum angle above 0 (the limit, when
    /// missing, is taken as the maximum).
    /// </returns>
    public static SteeringLockReading? ParseReadReply(
        byte[] data,
        int length)
    {
        object? root;
        try
        {
            root = CborReader.Read(data, length);
        }
        catch (FormatException)
        {
            return null;
        }

        if (root is not IDictionary<string, object?> packet
            || !packet.TryGetValue("Payload", out var payloadValue)
            || payloadValue is not IDictionary<string, object?> payload
            || Degrees(payload, GetMaximumAngle) is not { } maximum
            || maximum <= 0)
        {
            return null;
        }

        return new SteeringLockReading(maximum, Degrees(payload, GetLimitAngle) is > 0 and var limit ? limit : maximum);
    }

    private static int? Degrees(
        IDictionary<string, object?> payload,
        string key)
    {
        if (!payload.TryGetValue(key, out var value))
        {
            return null;
        }

        return value switch
        {
            long whole when whole is >= int.MinValue and <= int.MaxValue => (int)whole,
            double real when !double.IsNaN(real) && Math.Abs(real) < int.MaxValue => (int)Math.Round(real),
            _ => null,
        };
    }
}

/// <summary>
/// Talks to the PitHouse-compatible UDP control (MOZA Pit House, or the AZOM SimHub plugin) on this PC.
/// </summary>
/// <param name="endpoint">Where the control listens; <see cref="Local"/> for the usual <c>127.0.0.1:40288</c>.</param>
public sealed class PitHouseUdpClient(IPEndPoint endpoint) : ISteeringLockClient
{
    /// <summary>Gets a client for the control on <c>127.0.0.1:40288</c>.</summary>
    /// <returns>The client.</returns>
    public static PitHouseUdpClient Local() => new(new IPEndPoint(IPAddress.Loopback, PitHouseUdp.Port));

    /// <inheritdoc />
    public void Write(int degrees)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SendTo(PitHouseUdp.WritePacket(degrees), endpoint);
    }

    /// <inheritdoc />
    public SteeringLockReading? Read(TimeSpan timeout)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var replyPort = ((IPEndPoint)socket.LocalEndPoint!).Port;
        socket.SendTo(PitHouseUdp.ReadPacket(replyPort), endpoint);

        var buffer = new byte[65536];
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !socket.Poll((int)Math.Min(int.MaxValue, left.Ticks / 10), SelectMode.SelectRead))
            {
                return null;
            }

            int received;
            try
            {
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                received = socket.ReceiveFrom(buffer, ref from);
            }
            catch (SocketException)
            {
                // Windows reports "port unreachable" for the packet sent (ConnectionReset) when nothing listens on the
                // control's port; any other receive error is no answer either.
                return null;
            }

            if (PitHouseUdp.ParseReadReply(buffer, received) is { } reading)
            {
                return reading;
            }
        }
    }
}
