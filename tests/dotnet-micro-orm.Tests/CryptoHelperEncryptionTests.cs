#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DotnetMicroOrm.Utils;
using FluentAssertions;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Tests for the AES-256-GCM encryption in <see cref="CryptoHelper"/> and its legacy CBC fallback.
/// </summary>
public sealed class CryptoHelperEncryptionTests
{
    private const string AsciiKey = "0123456789abcdef0123456789abcdef-extra";
    private const string NonAsciiKey = "Ключ-шифрования-для-тестов-αβγ-0123456789";
    private const int GcmVersionByte = 0x02;
    private const int LegacyKeyLength = 32;

    /// <summary>
    /// Verifies that encrypting and then decrypting returns the original text, including non-ASCII characters.
    /// </summary>
    [Fact]
    public void EncryptDecrypt_RoundTrip_ReturnsOriginalPlaintext()
    {
        const string plaintext = "Hello, мир! Connection string: Server=.;Password=p@ss";

        var ciphertext = CryptoHelper.EncryptAes256(plaintext, AsciiKey);
        var decrypted = CryptoHelper.DecryptAes256(ciphertext, AsciiKey);

        decrypted.Should().Be(plaintext);
    }

    /// <summary>
    /// Verifies that new ciphertext uses the 0x02 version prefix followed by a 12-byte nonce and a 16-byte tag.
    /// </summary>
    [Fact]
    public void EncryptAes256_Output_HasVersionNonceTagLayout()
    {
        const string plaintext = "layout";

        var bytes = Convert.FromBase64String(CryptoHelper.EncryptAes256(plaintext, AsciiKey));

        bytes[0].Should().Be((byte)GcmVersionByte);
        bytes.Length.Should().Be(1 + 12 + 16 + Encoding.UTF8.GetByteCount(plaintext));
    }

    /// <summary>
    /// Verifies that changing one ciphertext byte makes decryption fail the authentication check.
    /// </summary>
    [Fact]
    public void DecryptAes256_SingleFlippedCiphertextByte_ThrowsCryptographicException()
    {
        var ciphertext = CryptoHelper.EncryptAes256("tamper-evident payload", AsciiKey);
        var bytes = Convert.FromBase64String(ciphertext);
        bytes[^1] ^= 0x01;
        var tampered = Convert.ToBase64String(bytes);

        Action act = () => CryptoHelper.DecryptAes256(tampered, AsciiKey);

        act.Should().Throw<CryptographicException>();
    }

    /// <summary>
    /// Verifies that decrypting with a different key fails the authentication check.
    /// </summary>
    [Fact]
    public void DecryptAes256_WrongKey_ThrowsCryptographicException()
    {
        var ciphertext = CryptoHelper.EncryptAes256("secret", AsciiKey);
        const string wrongKey = "ffffffffffffffffffffffffffffffff-other";

        Action act = () => CryptoHelper.DecryptAes256(ciphertext, wrongKey);

        act.Should().Throw<CryptographicException>();
    }

    /// <summary>
    /// Verifies that a non-ASCII key longer than 32 bytes in UTF-8 is accepted and round-trips.
    /// </summary>
    [Fact]
    public void EncryptDecrypt_NonAsciiKey_RoundTrips()
    {
        NonAsciiKey.Length.Should().BeGreaterThanOrEqualTo(LegacyKeyLength);
        Encoding.UTF8.GetByteCount(NonAsciiKey).Should().BeGreaterThan(LegacyKeyLength);

        var ciphertext = CryptoHelper.EncryptAes256("unicode key", NonAsciiKey);
        var decrypted = CryptoHelper.DecryptAes256(ciphertext, NonAsciiKey);

        decrypted.Should().Be("unicode key");
    }

    /// <summary>
    /// Verifies that ciphertext written by the old AES-256-CBC scheme (no version prefix, no MAC) still decrypts.
    /// </summary>
    [Fact]
    public void DecryptAes256_LegacyCbcCiphertext_StillDecrypts()
    {
        const string plaintext = "written before the GCM change";
        var legacy = EncryptLegacyCbc(plaintext, AsciiKey);

        var decrypted = CryptoHelper.DecryptAes256(legacy, AsciiKey);

        decrypted.Should().Be(plaintext);
    }

    /// <summary>
    /// Reproduces the pre-GCM algorithm: raw key = first 32 UTF-8 bytes of the key string, AES-256-CBC, PKCS7,
    /// random IV prepended to the output.
    /// </summary>
    private static string EncryptLegacyCbc(string plaintext, string key)
    {
        var keyBytes = Encoding.UTF8.GetBytes(key[..LegacyKeyLength]);
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.GenerateIV();

        using var encryptor = aes.CreateEncryptor(keyBytes, aes.IV);
        var cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

        return Convert.ToBase64String(aes.IV.Concat(cipherBytes).ToArray());
    }
}
