using System.Buffers.Binary;
using System.Text;
using DevDogs.TruckSimulator.GameData.Cameras;
using DevDogs.TruckSimulator.GameData.Files;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

public class CameraExtractionTests
{
    [Theory]
    [InlineData("ch_37007")]
    [InlineData("dlc_it_318")]
    [InlineData("speedcam_20")]
    public void Token_EncodeThenDecode_RoundTrips(string text)
    {
        var decoded = ScsToken.Decode(ScsToken.Encode(text));

        decoded.Should().Be(text);
    }

    [Fact]
    public void Token_KnownValue_EncodesBase38LowestDigitFirst()
    {
        var value = ScsToken.Encode("a1");

        value.Should().Be(11UL + 2UL * 38);
    }

    [Theory]
    [InlineData("toolongtoken1")]
    [InlineData("UPPER")]
    public void Token_InvalidText_Throws(string text)
    {
        var encode = () => ScsToken.Encode(text);

        encode.Should().Throw<ArgumentException>();
    }

    /// <summary>Node quaternions and fines from real drives (2026-10-10/11, ETS2 1.61.1.1, Berlin).</summary>
    [Theory]
    [InlineData(0.7323f, -0.681f, 85.8)]     // 580b28: never fined driving the other way (261°)
    [InlineData(-0.5678f, -0.8232f, 249.2)]  // 580b2d: fined driving 249°
    [InlineData(0.9261f, 0.3772f, 315.7)]    // 580b6b12: fined driving 319°
    [InlineData(1f, 0f, 0.0)]                // no rotation: forward is -Z, north
    public void CompassFromYawQuaternion_RealNodes_GivesEnforcedTravelHeading(
        float w,
        float y,
        double expected)
    {
        var facing = MapCameras.CompassFromYawQuaternion(w, y);

        facing.Should().BeApproximately(expected, 0.1);
    }

    [Fact]
    public void NodeFacing_SkipsItemReferenceAndReadsNodeRecordAtCamera()
    {
        const ulong node = 0x580b28fef7260000;
        var sector = new List<byte>();
        sector.AddRange(NodeRecord(node, 0, 0, 0, 0f, 0f));               // the item's own reference: zeros
        sector.AddRange(new byte[13]);
        sector.AddRange(NodeRecord(node, 10515.47, 42.48, -8840.67, 0.7323f, -0.681f));

        var facing = MapCameras.NodeFacing([.. sector], node, 10515.47, -8840.42);

        facing.Should().BeApproximately(85.8, 0.1);
    }

    [Fact]
    public void NodeFacing_NoRecordNearCamera_ReturnsNull()
    {
        var sector = NodeRecord(42, 0, 0, 0, 1f, 0f);

        var facing = MapCameras.NodeFacing(sector, 42, 5000, 5000);

        facing.Should().BeNull();
    }

    [Fact]
    public void PmgLocators_ReadsHookupPositionAndRotation()
    {
        PmgLocator[] written =
        [
            new("speedcam", "speedcam.20", new ModelPoint(7.24f, 0f, 5.82f), new ModelRotation(0.7071f, 0f, -0.7071f, 0f)),
            new("light", null, new ModelPoint(-1f, 2.5f, 0f), new ModelRotation(1f, 0f, 0f, 0f)),
        ];

        var locators = PmgLocators.Read(Pmg(written));

        locators.Should().Equal(written);
    }

    [Fact]
    public void ReversedHookups_ReadsReverseDirectionFromTheGamesHookupFile()
    {
        // unit/hookup/speed_camera.sii, ETS2 1.61.1.9.
        const string sii = """
            SiiNunit
            {

            speed_camera: speedcam.20
            {
            	trigger_distance: 8.0
            	measurement_distance: 20.0
            }
            speed_camera: speedcam.r
            {
            	trigger_distance: 8.0
            	measurement_distance: 20.0
            	reverse_direction: true
            }
            speed_camera: speedcam.toll
            {
            	trigger_distance: 8.0
            	measurement_distance: 0.0
            }
            }
            """;

        var reversed = CameraModels.ReversedHookups(sii);

        reversed.Should().BeEquivalentTo("speedcam.r");
    }

    /// <summary>Camera locators of real ETS2 1.61.1.9 models: quaternion w and y, hookup.</summary>
    [Theory]
    [InlineData(0f, 1f, "speedcam.20", 0.0)]           // speed_camera_ch (Berlin fines): locator turned round, enforces the node's way
    [InlineData(1f, 0f, "speedcam.20", 180.0)]         // speedcamera_01_fi: built facing the other way (Kouvola report)
    [InlineData(1f, 0f, "speedcam.r", 0.0)]            // speedcamera_hw_uk2: reverse hookup
    [InlineData(0f, 1f, "speedcam.r", 180.0)]          // speed_camera_02_be: reverse hookup, locator turned round
    [InlineData(0.7071f, -0.7071f, "speedcam.20", 270.0)] // speedcamera_01_es_ibe: built side-on
    [InlineData(0.7071f, 0.7071f, "speedcam.r", 270.0)]   // speedcamera_small_02_orange_it
    public void Direction_LocatorYawAndHookup_GiveEnforcedDirectionRelativeToNode(
        float w,
        float y,
        string hookup,
        double expected)
    {
        var direction = CameraModels.Direction([Locator(hookup, w, y)], Reversed);

        direction.Should().BeApproximately(expected, 0.1);
    }

    [Fact]
    public void Direction_LocatorsInOppositeDirections_IsTwoWay()
    {
        // speedcamera_hw_dk: one locator each side of the road, turned opposite ways.
        var direction = CameraModels.Direction([Locator("speedcam.20", 1f, 0f), Locator("speedcam.20", 0f, 1f)], Reversed);

        direction.Should().BeNull();
    }

    [Fact]
    public void Direction_SeveralLocatorsSameDirection_IsThatDirection()
    {
        // speedcamera_v01_gr: three locators, all turned round (0.003 rad apart at most).
        var direction = CameraModels.Direction(
            [Locator("speedcam.20", 0f, 1f), Locator("speedcam.20", 0.003f, 1f), Locator("speedcam.r", 1f, 0f)],
            Reversed);

        direction.Should().BeApproximately(0.0, 0.5);
    }

    [Theory]
    [InlineData("model2/speedcamera/speedcamera_small_01_it", 90.0, 270.0)]        // its hookup contradicts its placement (Italy report)
    [InlineData("model2/speedcamera/speedcamera_small_02_orange_it", 270.0, 270.0)] // same locator, reverse hookup: right as is
    [InlineData("model/sign/traffic/ch/speed_camera_ch", 0.0, 0.0)]
    public void Corrected_TurnsOnlyListedModels(
        string model,
        double direction,
        double expected)
    {
        CameraModels.Corrected(model, direction).Should().Be(expected);
    }

    [Fact]
    public void Corrected_TwoWayCamera_StaysTwoWay()
    {
        CameraModels.Corrected("model2/speedcamera/speedcamera_small_01_it", null).Should().BeNull();
    }

    [Theory]
    [InlineData(338.6, 0.0, 338.6)]     // Erfurt hw_ch pair, game data kept (median-mounted, owner check 2026-11-01)
    [InlineData(249.2, 180.0, 69.2)]
    [InlineData(350.0, 20.0, 10.0)]     // wraps past north
    [InlineData(180.0, 180.0, 0.0)]     // 360 -> 0
    public void Facing_TurnsNodeHeadingByModelDirection(
        double node,
        double direction,
        double expected)
    {
        var facing = MapCameras.Facing(node, direction);

        facing.Should().BeApproximately(expected, 0.05);
    }

    [Theory]
    [InlineData(null, 0.0)]
    [InlineData(90.0, null)]
    public void Facing_UnknownNodeOrTwoWayCamera_IsEmpty(
        double? node,
        double? direction)
    {
        var facing = MapCameras.Facing(node, direction);

        facing.Should().BeNull();
    }

    [Fact]
    public void PmgLocators_NotAPmg_Throws()
    {
        var read = () => PmgLocators.Read(new byte[200]);

        read.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ParseUnits_FindsSignAndModelUnitsWithTheirModelAndItemType()
    {
        const string sii = """
            SiiNunit
            {
            sign_model : sign.ch_37007
            {
             model_desc: "/model/sign/traffic/ch/speed_camera_ch.pmd"
             category: "traffic"
            }
            sign_template : sign.tmpl
            {
             model_desc: "/model/sign/navigation/board.pmd"
            }
            model_def : model.nm_474
            {
             model_desc: "/model/sign/speedcamera/speedcamera_pole.pmd"
            }
            }
            """;

        var units = CameraModels.ParseUnits(sii).ToList();

        units.Should().Equal(
            (new PlacingUnit("sign.ch_37007", MapCameras.SignItemType), "model/sign/traffic/ch/speed_camera_ch"),
            (new PlacingUnit("model.nm_474", MapCameras.ModelItemType), "model/sign/speedcamera/speedcamera_pole"));
    }

    [Fact]
    public void Find_AtsLayout_FindsModelDefCameraAndPoliceTrap()
    {
        var game = Directory.CreateTempSubdirectory("ddtruck-cameras-");
        try
        {
            Directory.CreateDirectory(Path.Combine(game.FullName, "def", "world"));
            Directory.CreateDirectory(Path.Combine(game.FullName, "unit", "hookup"));
            Directory.CreateDirectory(Path.Combine(game.FullName, "model", "sign", "speedcamera"));
            File.WriteAllText(Path.Combine(game.FullName, "unit", "hookup", "speed_camera.sii"), """
                SiiNunit
                {
                speed_camera: speedcam.11
                {
                	trigger_distance: 14.0
                }
                }
                """);
            File.WriteAllText(Path.Combine(game.FullName, "def", "world", "model.sii"), """
                SiiNunit
                {
                model_def : model.225
                {
                	model_desc: "/model/sign/speedcamera/police_sc.pmd"
                }
                model_def : model.nm_474
                {
                	model_desc: "/model/sign/speedcamera/speedcamera_pole.pmd"
                }
                model_def : model.tree
                {
                	model_desc: "/model/sign/speedcamera/tree.pmd"
                }
                }
                """);
            var folder = Path.Combine(game.FullName, "model", "sign", "speedcamera");
            File.WriteAllBytes(Path.Combine(folder, "police_sc.pmg"), Pmg(
                Locator("police.always.parked.physics.driver", 1f, 0f),
                Locator("police_car.basic", 1f, 0f)));
            File.WriteAllBytes(Path.Combine(folder, "speedcamera_pole.pmg"), Pmg(Locator("speedcam.11", 0f, 1f)));
            File.WriteAllBytes(Path.Combine(folder, "tree.pmg"), Pmg(Locator("lamp", 1f, 0f)));

            using var files = new FolderGameFiles(game.FullName);
            var scan = CameraModels.Find(files);

            scan.Models.Should().Be(3);
            scan.ModelsRead.Should().Be(3);
            scan.Cameras.Should().BeEquivalentTo(new[]
            {
                new CameraModel("model/sign/speedcamera/police_sc", [new PlacingUnit("model.225", MapCameras.ModelItemType)], null, CameraKind.Trap),
                new CameraModel("model/sign/speedcamera/speedcamera_pole", [new PlacingUnit("model.nm_474", MapCameras.ModelItemType)], 0.0),
            });
        }
        finally
        {
            game.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(44.0, "44.0")]
    [InlineData(916.5, "916.5")]
    [InlineData(-8840.42, "-8840.42")]
    public void Number_FormatsLikePythonFloat(
        double value,
        string expected)
    {
        var text = CameraDatabaseFile.Number(value);

        text.Should().Be(expected);
    }

    [Fact]
    public void ToCsv_WritesFacingEmptyWhenUnknownAndKind()
    {
        MapCamera[] cameras =
        [
            new(0x580b28fe81260001, 10515.47, 44.14, -8840.42, "sign.ch_37007", "speed_camera_ch", "sec+0002-0003", 85.8),
            new(0x1, 1, 2, 3, "sign.x", "cam", "sec+0000+0000", null),
            new(0x2, 4, 5, 6, "model.225", "police_sc", "sec+0000+0008", null, CameraKind.Trap),
        ];

        var csv = CameraDatabaseFile.ToCsv(cameras);

        csv.Should().Be(
            "uid,x,y,z,unit,model,sector,facing,kind\n"
            + "580b28fe81260001,10515.47,44.14,-8840.42,sign.ch_37007,speed_camera_ch,sec+0002-0003,85.8,camera\n"
            + "0000000000000001,1.0,2.0,3.0,sign.x,cam,sec+0000+0000,,camera\n"
            + "0000000000000002,4.0,5.0,6.0,model.225,police_sc,sec+0000+0008,,trap\n");
    }

    private static byte[] NodeRecord(
        ulong uid,
        double x,
        double y,
        double z,
        float w,
        float qy)
    {
        var record = new byte[36];
        BinaryPrimitives.WriteUInt64LittleEndian(record, uid);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8), (int)Math.Round(x * 256));
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(12), (int)Math.Round(y * 256));
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(16), (int)Math.Round(z * 256));
        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(20), w);
        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(28), qy);
        return record;
    }

    private static readonly ISet<string> Reversed = new HashSet<string> { "speedcam.r" };

    /// <summary>A locator turned about +Y by the quaternion's w and y.</summary>
    private static PmgLocator Locator(
        string hookup,
        float w,
        float y) => new("speedcam", hookup, new ModelPoint(0f, 0f, 0f), new ModelRotation(w, 0f, y, 0f));

    /// <summary>A minimal PMG 0x15: header, locator table, string pool.</summary>
    private static byte[] Pmg(params PmgLocator[] locators)
    {
        const int header = 112;
        var strings = new MemoryStream();
        var table = new byte[locators.Length * 44];
        for (var i = 0; i < locators.Length; i++)
        {
            var entry = table.AsSpan(i * 44);
            BinaryPrimitives.WriteUInt64LittleEndian(entry, ScsToken.Encode(locators[i].Name));
            var (position, rotation) = (locators[i].Position, locators[i].Rotation);
            float[] values = [position.X, position.Y, position.Z, 1f, rotation.W, rotation.X, rotation.Y, rotation.Z];
            for (var v = 0; v < values.Length; v++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(entry[(8 + v * 4)..], values[v]);
            }

            var hookupAt = -1;
            if (locators[i].Hookup is { } hookup)
            {
                hookupAt = (int)strings.Length;
                strings.Write(Encoding.ASCII.GetBytes(hookup + "\0"));
            }

            BinaryPrimitives.WriteInt32LittleEndian(entry[40..], hookupAt);
        }

        var pmg = new byte[header + table.Length + strings.Length];
        pmg[0] = 0x15;
        "gmP"u8.CopyTo(pmg.AsSpan(1));
        BinaryPrimitives.WriteInt32LittleEndian(pmg.AsSpan(20), locators.Length);
        BinaryPrimitives.WriteInt32LittleEndian(pmg.AsSpan(80), header);
        BinaryPrimitives.WriteInt32LittleEndian(pmg.AsSpan(88), header + table.Length);
        table.CopyTo(pmg.AsSpan(header));
        strings.ToArray().CopyTo(pmg.AsSpan(header + table.Length));
        return pmg;
    }
}
