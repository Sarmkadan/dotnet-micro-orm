#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DotnetMicroOrm.Utils;

/// <summary>
/// Provides cryptographic operations: hashing, encryption, and secure random generation.
/// Uses modern algorithms (PBKDF2, AES-256) with proper salt/IV handling.
/// Critical for password storage and sensitive data protection.
/// </summary>
public static class CryptoHelper
{
    // Existing cryptographic parameters
    private const int SaltLength = 16;
    private const int HashLength = 32;
    private const int Iterations = 10000;

    // New extracted constants
    private const int MinTokenLength = 16;
    private const int DefaultTokenLength = 32;
    private const int MinKeyLength = 32;

    // AES-GCM envelope: version | nonce | tag | ciphertext
    private const byte GcmFormatVersion = 0x02;
    private const int GcmNonceLength = 12;
    private const int GcmTagLength = 16;

    /// <summary>
    /// Creates a salted hash of a password using PBKDF2-SHA256
    /// Returns base64-encoded salt + hash for storage in database
    /// </summary>
    /// <param name="password">The plaintext password to hash.</param>
    /// <returns>A base64-encoded string containing the salt and hash.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="password"/> is null or whitespace.</exception>
    public static string HashPassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Password cannot be empty", nameof(password));

        using (var rng = RandomNumberGenerator.Create())
        {
            var salt = new byte[SaltLength];
            rng.GetBytes(salt);

            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashLength);
            var hashBytes = new byte[SaltLength + HashLength];

            Buffer.BlockCopy(salt, 0, hashBytes, 0, SaltLength);
            Buffer.BlockCopy(hash, 0, hashBytes, SaltLength, HashLength);

            return Convert.ToBase64String(hashBytes);
        }
    }

    /// <summary>
    /// Verifies a password against a stored hash created by HashPassword
    /// Uses constant-time comparison to prevent timing attacks
    /// </summary>
    /// <param name="password">The plaintext password to verify.</param>
    /// <param name="storedHash">The base64-encoded salt + hash previously produced by <see cref="HashPassword"/>.</param>
    /// <returns><see langword="true"/> if the password matches; otherwise, <see langword="false"/>.</returns>
    public static bool VerifyPassword(string password, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(storedHash))
            return false;

        try
        {
            var hashBytes = Convert.FromBase64String(storedHash);

            if (hashBytes.Length != SaltLength + HashLength)
                return false;

            var salt = new byte[SaltLength];
            Buffer.BlockCopy(hashBytes, 0, salt, 0, SaltLength);

            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashLength);

            // Constant-time comparison to prevent timing attacks
            var storedHashPortion = new byte[HashLength];
            Buffer.BlockCopy(hashBytes, SaltLength, storedHashPortion, 0, HashLength);

            return CryptographicEquals(hash, storedHashPortion);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Generates a cryptographically secure random token suitable for API keys/tokens
    /// </summary>
    /// <param name="length">The number of random bytes to generate. Must be at least <see cref="MinTokenLength"/>.</param>
    /// <returns>A base64-encoded string of the generated random bytes.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="length"/> is less than <see cref="MinTokenLength"/>.</exception>
    public static string GenerateSecureToken(int length = DefaultTokenLength)
    {
        if (length < MinTokenLength)
            throw new ArgumentException($"Token length must be at least {MinTokenLength} bytes", nameof(length));

        using (var rng = RandomNumberGenerator.Create())
        {
            var tokenBytes = new byte[length];
            rng.GetBytes(tokenBytes);
            return Convert.ToBase64String(tokenBytes);
        }
    }

    /// <summary>
    /// Creates SHA256 hash of a string (not suitable for passwords, use HashPassword instead)
    /// Used for checksums and data integrity verification
    /// </summary>
    /// <param name="input">The string to hash.</param>
    /// <returns>A hexadecimal string representation of the SHA256 hash.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="input"/> is null or whitespace.</exception>
    public static string ComputeSha256(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input))
            throw new ArgumentException("Input cannot be empty", nameof(input));

        using (var sha256 = SHA256.Create())
        {
            var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(hashBytes);
        }
    }

    /// <summary>
    /// Encrypts a string using AES-256-GCM with a random 12-byte nonce.
    /// Returns base64-encoded version byte (0x02) + nonce + 16-byte authentication tag + ciphertext
    /// </summary>
    /// <param name="plaintext">The plaintext to encrypt.</param>
    /// <param name="key">The encryption key. Must be at least <see cref="MinKeyLength"/> characters; the whole string is hashed with SHA-256 to derive the 256-bit key.</param>
    /// <returns>A base64-encoded string containing the version, nonce, tag and ciphertext.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="plaintext"/> is empty, or <paramref name="key"/> is null or shorter than <see cref="MinKeyLength"/> characters.</exception>
    public static string EncryptAes256(string plaintext, string key)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(key);
        if (string.IsNullOrEmpty(plaintext))
            throw new ArgumentException("Plaintext cannot be empty", nameof(plaintext));
        if (string.IsNullOrEmpty(key) || key.Length < MinKeyLength)
            throw new ArgumentException($"Key must be at least {MinKeyLength} characters", nameof(key));

        var keyBytes = DeriveGcmKey(key);
        var nonce = new byte[GcmNonceLength];
        RandomNumberGenerator.Fill(nonce);

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertextBytes = new byte[plainBytes.Length];
        var tag = new byte[GcmTagLength];

        using (var aes = new AesGcm(keyBytes, GcmTagLength))
        {
            aes.Encrypt(nonce, plainBytes, ciphertextBytes, tag);
        }

        var output = new byte[1 + GcmNonceLength + GcmTagLength + ciphertextBytes.Length];
        output[0] = GcmFormatVersion;
        Buffer.BlockCopy(nonce, 0, output, 1, GcmNonceLength);
        Buffer.BlockCopy(tag, 0, output, 1 + GcmNonceLength, GcmTagLength);
        Buffer.BlockCopy(ciphertextBytes, 0, output, 1 + GcmNonceLength + GcmTagLength, ciphertextBytes.Length);

        return Convert.ToBase64String(output);
    }

    /// <summary>
    /// Decrypts a string created by EncryptAes256 and verifies its authentication tag.
    /// Input without the 0x02 version prefix is decrypted with the legacy unauthenticated AES-256-CBC scheme.
    /// </summary>
    /// <param name="ciphertext">The base64-encoded ciphertext to decrypt.</param>
    /// <param name="key">The encryption key. Must be at least <see cref="MinKeyLength"/> characters; the whole string is hashed with SHA-256 to derive the 256-bit key.</param>
    /// <returns>The decrypted plaintext string.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="ciphertext"/> is empty, or <paramref name="key"/> is null or shorter than <see cref="MinKeyLength"/> characters.</exception>
    /// <exception cref="CryptographicException">Thrown when the authentication tag does not verify (tampered data or wrong key) or the payload is truncated.</exception>
    public static string DecryptAes256(string ciphertext, string key)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        ArgumentNullException.ThrowIfNull(key);
        if (string.IsNullOrEmpty(ciphertext))
            throw new ArgumentException("Ciphertext cannot be empty", nameof(ciphertext));
        if (string.IsNullOrEmpty(key) || key.Length < MinKeyLength)
            throw new ArgumentException($"Key must be at least {MinKeyLength} characters", nameof(key));

        var ciphertextBytes = Convert.FromBase64String(ciphertext);

        if (ciphertextBytes.Length > 0 && ciphertextBytes[0] != GcmFormatVersion)
            return DecryptLegacyAes256Cbc(ciphertextBytes, key);

        var headerLength = 1 + GcmNonceLength + GcmTagLength;
        if (ciphertextBytes.Length <= headerLength)
            throw new CryptographicException("Ciphertext is truncated.");

        var nonce = new byte[GcmNonceLength];
        var tag = new byte[GcmTagLength];
        var encrypted = new byte[ciphertextBytes.Length - headerLength];
        Buffer.BlockCopy(ciphertextBytes, 1, nonce, 0, GcmNonceLength);
        Buffer.BlockCopy(ciphertextBytes, 1 + GcmNonceLength, tag, 0, GcmTagLength);
        Buffer.BlockCopy(ciphertextBytes, headerLength, encrypted, 0, encrypted.Length);

        var plainBytes = new byte[encrypted.Length];
        using (var aes = new AesGcm(DeriveGcmKey(key), GcmTagLength))
        {
            // Throws CryptographicException when the tag does not match.
            aes.Decrypt(nonce, encrypted, tag, plainBytes);
        }

        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// Derives the 256-bit AES-GCM key from the full key string.
    /// </summary>
    private static byte[] DeriveGcmKey(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>
    /// Obsolete: decrypts the AES-256-CBC format (base64 IV + ciphertext, no MAC) written by versions before the AES-GCM change.
    /// The first <see cref="MinKeyLength"/> characters are used as the raw key. Unauthenticated; kept only to read existing data.
    /// </summary>
    private static string DecryptLegacyAes256Cbc(byte[] ciphertextBytes, string key)
    {
        var keyBytes = Encoding.UTF8.GetBytes(key[..MinKeyLength]);

        using (var aes = Aes.Create())
        {
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            var iv = new byte[aes.IV.Length];
            Buffer.BlockCopy(ciphertextBytes, 0, iv, 0, iv.Length);

            using (var decryptor = aes.CreateDecryptor(keyBytes, iv))
            using (var ms = new MemoryStream(ciphertextBytes, iv.Length, ciphertextBytes.Length - iv.Length))
            using (var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read))
            using (var sr = new StreamReader(cs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }
    }

    /// <summary>
    /// Constant-time comparison to prevent timing attacks
    /// </summary>
    private static bool CryptographicEquals(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return false;

        int result = 0;
        for (int i = 0; i < a.Length; i++)
            result |= a[i] ^ b[i];

        return result == 0;
    }
}
