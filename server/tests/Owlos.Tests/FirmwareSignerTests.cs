using System.Security.Cryptography;
using Owlos.Application;
using Owlos.FakeBoard;

namespace Owlos.Tests;

/// <summary>
/// The server's firmware key (README.md 6, docs/PROTOCOL.md 12): made from the pepper, the same for the same pepper. The
/// tests' pepper (0..31) gives the key of the vector firmware/pc/test.c checks with the boards' C: what .NET signs, a board
/// takes, and a byte changed it does not.
/// </summary>
public class FirmwareSignerTests
{
    private const string VectorKey =
        "04e68ecc30a38c9d6b74ecc59c6a2a9da8fd2d56af8d46e1bedc2155b1209e21db2b7cca31926534dd3d28eae78aea5651eb82ca519079e36822fd4835022ead4b";

    private const string VectorSignature =
        "b57aca9ad08f3a49cec02b09f380f8c9d4a963e331ad0d1e957e58ad3e3b8c8b7969bae410def0d68fa637ba6cc634a5faf9f0b5fb67a338af9aea7ad06f7647";

    /// <summary>The vector's firmware: 1000 bytes, i * 7 + 3.</summary>
    private static byte[] VectorFirmware() => Enumerable.Range(0, 1000).Select(i => (byte)(i * 7 + 3)).ToArray();

    [Fact]
    public void The_key_of_the_tests_pepper_is_the_one_the_boards_C_checks()
    {
        using FirmwareSigner signer = new FirmwareSigner(Harness.KeysOf(Harness.Pepper));
        Assert.Equal(VectorKey, Convert.ToHexString(signer.PublicKey).ToLowerInvariant());
        Assert.Equal("88vDAF8tdIXoTzuCz_oUSA", signer.Fingerprint);
        Assert.Equal("f3cbc3005f2d7485e84f3b82cffa1448", Convert.ToHexString(SHA256.HashData(signer.PublicKey)[..16]).ToLowerInvariant());
        Assert.Equal("1e9bc38cbf860b9ec31918b065f9b52476c549a782e0e7990bed8ce3868d2371",
                     Convert.ToHexString(SHA256.HashData(VectorFirmware())).ToLowerInvariant());
        Assert.True(BoardClient.Holds(signer.PublicKey, VectorFirmware(), Convert.FromHexString(VectorSignature)));
    }

    [Fact]
    public void What_it_signs_holds_under_its_key_and_a_byte_changed_does_not()
    {
        using FirmwareSigner signer = new FirmwareSigner(Harness.KeysOf(Harness.Pepper));
        byte[] firmware = BoardClient.Image("0.1.0+0123456789ab", 50_000);
        byte[] signature = signer.Sign(firmware);
        Assert.Equal(64, signature.Length);
        Assert.True(BoardClient.Holds(signer.PublicKey, firmware, signature));
        firmware[40_000] ^= 1;
        Assert.False(BoardClient.Holds(signer.PublicKey, firmware, signature));
        firmware[40_000] ^= 1;
        signature[5] ^= 0x10;
        Assert.False(BoardClient.Holds(signer.PublicKey, firmware, signature));
    }

    [Fact]
    public void The_same_pepper_gives_the_same_key_and_another_another()
    {
        using FirmwareSigner first = new FirmwareSigner(Harness.KeysOf(Harness.Pepper));
        using FirmwareSigner again = new FirmwareSigner(Harness.KeysOf(Harness.Pepper));
        byte[] other = Harness.Pepper.Select(b => (byte)(b ^ 0x5a)).ToArray();
        using FirmwareSigner another = new FirmwareSigner(Harness.KeysOf(other));
        Assert.Equal(first.PublicKey, again.PublicKey);
        Assert.Equal(first.Fingerprint, again.Fingerprint);
        Assert.NotEqual(first.Fingerprint, another.Fingerprint);
        byte[] firmware = BoardClient.Image("0.1.0", 2_000);
        Assert.False(BoardClient.Holds(first.PublicKey, firmware, another.Sign(firmware)));
        Assert.Equal(22, first.Fingerprint.Length);
        Assert.Equal(first.Fingerprint, FirmwareSigner.FingerprintOf(first.PublicKey));
    }

    [Fact]
    public void Its_seed_is_the_peppers_own_derivation_and_the_old_keys_stay_as_they_were()
    {
        EmailKeys keys = Harness.KeysOf(Harness.Pepper);
        Assert.Equal(keys.Derive("totp seal v1"), keys.Derive("totp seal v1", 32));
        Assert.Equal(keys.Derive("board key seal v1"), keys.Derive("board key seal v1", 32));
        Assert.Equal(48, keys.Derive("firmware key v1", 48).Length);
        Assert.NotEqual(keys.Derive("firmware key v1", 48)[..32], keys.Derive("totp seal v1"));
        Assert.Throws<ArgumentException>(() => new FirmwareSigner(new byte[32]));
    }
}
