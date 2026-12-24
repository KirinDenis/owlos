using System.Text.Json;
using Owlos.FirmwarePack;

namespace Owlos.Tests;

/// <summary>A firmware build becomes what the panel flashes: the parts at flash_args' own addresses.</summary>
public class FirmwarePackTests
{
    // As ESP-IDF 5.5 writes it for an ESP32 with the OTA partition table (firmware/partitions.csv).
    private const string Esp32FlashArgs =
        "--flash_mode dio --flash_freq 40m --flash_size 4MB\n" +
        "0x1000 bootloader/bootloader.bin\n" +
        "0x20000 owlos.bin\n" +
        "0x8000 partition_table/partition-table.bin\n" +
        "0x19000 ota_data_initial.bin\n";

    [Fact]
    public void Flash_args_gives_every_part_at_its_own_address()
    {
        FlashArgs? f = FlashArgs.Parse(Esp32FlashArgs, out string? why);

        Assert.NotNull(f);
        Assert.Null(why);
        Assert.Equal("dio", f.Mode);
        Assert.Equal("40m", f.Freq);
        Assert.Equal("4MB", f.Size);
        Assert.Equal(
            [new FlashPart(0x1000, "bootloader/bootloader.bin"), new FlashPart(0x20000, "owlos.bin"),
             new FlashPart(0x8000, "partition_table/partition-table.bin"), new FlashPart(0x19000, "ota_data_initial.bin")],
            f.Parts);
    }

    [Fact]
    public void Flash_args_with_windows_line_ends_and_slashes_reads_the_same()
    {
        FlashArgs? f = FlashArgs.Parse("--flash_mode dio\r\n0x0 bootloader\\bootloader.bin\r\n", out _);

        Assert.NotNull(f);
        Assert.Equal([new FlashPart(0, "bootloader/bootloader.bin")], f.Parts);
    }

    [Theory]
    [InlineData("--flash_mode dio\n")]                                  // no files
    [InlineData("--flash_mode dio\n1000 owlos.bin\n")]                  // an address that is not hex
    [InlineData("--flash_mode dio\n0x1000\n")]                          // an address with no file
    [InlineData("0x1000 a/owlos.bin\n0x20000 b/owlos.bin\n")]           // two parts would be one file next to the manifest
    public void Flash_args_that_esp_idf_did_not_write_is_refused(string text)
    {
        Assert.Null(FlashArgs.Parse(text, out string? why));
        Assert.NotNull(why);
    }

    [Fact]
    public void The_manifest_is_esp_web_tools_shape_with_the_files_by_name()
    {
        FlashArgs f = FlashArgs.Parse(Esp32FlashArgs, out _)!;

        string json = Manifest.Write("esp32s3", "ESP32-S3", "0.1.0", f);

        using JsonDocument d = JsonDocument.Parse(json);
        JsonElement r = d.RootElement;
        Assert.Equal("OWLOS for the ESP32-S3", r.GetProperty("name").GetString());
        Assert.Equal("0.1.0", r.GetProperty("version").GetString());
        Assert.Equal("esp32s3", r.GetProperty("chip").GetString());
        Assert.Equal("4MB", r.GetProperty("flash").GetProperty("size").GetString());
        JsonElement build = Assert.Single(r.GetProperty("builds").EnumerateArray());
        Assert.Equal("ESP32-S3", build.GetProperty("chipFamily").GetString());
        List<(string, long)> parts = build.GetProperty("parts").EnumerateArray()
            .Select(p => (p.GetProperty("path").GetString()!, p.GetProperty("offset").GetInt64())).ToList();
        Assert.Equal([("bootloader.bin", 0x1000L), ("owlos.bin", 0x20000L), ("partition-table.bin", 0x8000L), ("ota_data_initial.bin", 0x19000L)], parts);
    }

    [Fact]
    public void Every_controller_chip_s_title_is_a_chip_family_esptool_knows()
    {
        string[] families = ["ESP32", "ESP32-S2", "ESP32-S3", "ESP32-C3", "ESP32-C6"];
        foreach (Owlos.Application.CatalogChip c in Harness.Catalog.ControllerChips)
        {
            Assert.Contains(c.Title, families);
        }
    }
}
