#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using DotnetMicroOrm.Utils;
using FluentAssertions;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Tests for the password hashing, secure token and SHA-256 methods of <see cref="CryptoHelper"/>.
/// </summary>
public sealed class CryptoHelperHashingTests
{
    private const string Password = "Correct-Horse-Battery-Staple-42";
    private const int SaltAndHashBytes = 16 + 32;
    private const int MinTokenLength = 16;
    private const int DefaultTokenLength = 32;
    private const int TokenSampleCount = 1000;
    private const string Sha256OfAbc = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";

    /// <summary>
    /// Verifies that hashing the same password twice yields different output because each call uses a fresh random salt.
    /// </summary>
    [Fact]
    public void HashPassword_SamePasswordTwice_ProducesDifferentHashes()
    {
        var first = CryptoHelper.HashPassword(Password);
        var second = CryptoHelper.HashPassword(Password);

        first.Should().NotBe(second);
    }

    /// <summary>
    /// Verifies that the stored hash is base64 of 16 salt bytes followed by 32 hash bytes.
    /// </summary>
    [Fact]
    public void HashPassword_Output_IsBase64OfSaltAndHash()
    {
        var stored = CryptoHelper.HashPassword(Password);

        Convert.FromBase64String(stored).Should().HaveCount(SaltAndHashBytes);
    }

    /// <summary>
    /// Verifies that a null password is rejected with <see cref="ArgumentNullException"/>.
    /// </summary>
    [Fact]
    public void HashPassword_NullPassword_ThrowsArgumentNullException()
    {
        var act = () => CryptoHelper.HashPassword(null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("password");
    }

    /// <summary>
    /// Verifies that an empty password is rejected with <see cref="ArgumentException"/>.
    /// </summary>
    [Fact]
    public void HashPassword_EmptyPassword_ThrowsArgumentException()
    {
        var act = () => CryptoHelper.HashPassword(string.Empty);

        act.Should().Throw<ArgumentException>().WithParameterName("password");
    }

    /// <summary>
    /// Verifies that the correct password verifies against its stored hash.
    /// </summary>
    [Fact]
    public void VerifyPassword_CorrectPassword_ReturnsTrue()
    {
        var stored = CryptoHelper.HashPassword(Password);

        CryptoHelper.VerifyPassword(Password, stored).Should().BeTrue();
    }

    /// <summary>
    /// Verifies that a different password does not verify against the stored hash.
    /// </summary>
    [Fact]
    public void VerifyPassword_WrongPassword_ReturnsFalse()
    {
        var stored = CryptoHelper.HashPassword(Password);

        CryptoHelper.VerifyPassword("Wrong-Password-123", stored).Should().BeFalse();
    }

    /// <summary>
    /// Verifies that password comparison is case-sensitive.
    /// </summary>
    [Fact]
    public void VerifyPassword_DifferentCase_ReturnsFalse()
    {
        var stored = CryptoHelper.HashPassword(Password);

        CryptoHelper.VerifyPassword(Password.ToUpperInvariant(), stored).Should().BeFalse();
        CryptoHelper.VerifyPassword(Password.ToLowerInvariant(), stored).Should().BeFalse();
    }

    /// <summary>
    /// Verifies that an empty password never verifies, even against a valid stored hash.
    /// </summary>
    [Fact]
    public void VerifyPassword_EmptyPassword_ReturnsFalse()
    {
        var stored = CryptoHelper.HashPassword(Password);

        CryptoHelper.VerifyPassword(string.Empty, stored).Should().BeFalse();
    }

    /// <summary>
    /// Verifies that malformed stored hashes make VerifyPassword return false instead of throwing.
    /// </summary>
    /// <param name="malformedHash">A stored hash that is not valid base64, is truncated, uses a wrong separator, or is empty.</param>
    [Theory]
    [InlineData("not base64 !!")]
    [InlineData("c2FsdA:aGFzaA")]
    [InlineData("salt:hash")]
    [InlineData("")]
    public void VerifyPassword_MalformedStoredHash_ReturnsFalseWithoutThrowing(string malformedHash)
    {
        var verified = CryptoHelper.VerifyPassword(Password, malformedHash);

        verified.Should().BeFalse();
    }

    /// <summary>
    /// Verifies that a truncated stored hash (valid base64, wrong length) returns false instead of throwing.
    /// </summary>
    [Fact]
    public void VerifyPassword_TruncatedStoredHash_ReturnsFalse()
    {
        var stored = CryptoHelper.HashPassword(Password);
        var truncated = stored[..(stored.Length - 4)];

        CryptoHelper.VerifyPassword(Password, truncated).Should().BeFalse();
    }

    /// <summary>
    /// Verifies that GenerateSecureToken rejects lengths below the minimum token length.
    /// </summary>
    [Fact]
    public void GenerateSecureToken_LengthBelowMinimum_ThrowsArgumentException()
    {
        var act = () => CryptoHelper.GenerateSecureToken(MinTokenLength - 1);

        act.Should().Throw<ArgumentException>().WithParameterName("length");
    }

    /// <summary>
    /// Verifies that the minimum token length itself is accepted.
    /// </summary>
    [Fact]
    public void GenerateSecureToken_LengthAtMinimum_Succeeds()
    {
        var token = CryptoHelper.GenerateSecureToken(MinTokenLength);

        Convert.FromBase64String(token).Should().HaveCount(MinTokenLength);
    }

    /// <summary>
    /// Verifies that the default call produces base64 that decodes to the default number of bytes.
    /// </summary>
    [Fact]
    public void GenerateSecureToken_Default_DecodesToDefaultLength()
    {
        var token = CryptoHelper.GenerateSecureToken();

        Convert.FromBase64String(token).Should().HaveCount(DefaultTokenLength);
    }

    /// <summary>
    /// Verifies that the token decodes to exactly the requested number of bytes for a non-default length.
    /// </summary>
    [Fact]
    public void GenerateSecureToken_CustomLength_DecodesToRequestedLength()
    {
        const int length = 48;

        var token = CryptoHelper.GenerateSecureToken(length);

        Convert.FromBase64String(token).Should().HaveCount(length);
    }

    /// <summary>
    /// Verifies that 1000 generated tokens are all distinct.
    /// </summary>
    [Fact]
    public void GenerateSecureToken_ThousandCalls_ProduceDistinctValues()
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < TokenSampleCount; i++)
            tokens.Add(CryptoHelper.GenerateSecureToken());

        tokens.Should().HaveCount(TokenSampleCount);
    }

    /// <summary>
    /// Verifies that ComputeSha256 matches the standard test vector for "abc", as uppercase hex.
    /// </summary>
    [Fact]
    public void ComputeSha256_KnownVector_ReturnsUppercaseHex()
    {
        CryptoHelper.ComputeSha256("abc").Should().Be(Sha256OfAbc);
    }
}
