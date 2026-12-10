#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetMicroOrm.Integration;
using Xunit;

namespace DotnetMicroOrm.Tests;

/// <summary>
/// Tests for UrlSsrfValidator.IsUrlSafe address classification across IP literal forms
/// </summary>
public class UrlSsrfValidatorTests
{
    [Theory]
    // IPv4-mapped IPv6 loopback and metadata endpoint
    [InlineData("https://[::ffff:127.0.0.1]/", false, false, false)]
    [InlineData("https://[::ffff:127.0.0.1]/", false, true, false)]
    [InlineData("https://[::ffff:169.254.169.254]/", false, false, false)]
    [InlineData("https://[::ffff:169.254.169.254]/", false, true, false)]
    // IPv4-mapped private ranges: blocked by default, allowed only with allowPrivateNetworks
    [InlineData("https://[::ffff:10.0.0.1]/", false, false, false)]
    [InlineData("https://[::ffff:10.0.0.1]/", false, true, true)]
    [InlineData("https://[::ffff:100.64.0.1]/", false, false, false)]
    [InlineData("https://[::ffff:0.0.0.0]/", false, false, false)]
    // Decimal and hex IPv4 host forms
    [InlineData("https://2130706433/", false, false, false)]
    [InlineData("https://0x7f000001/", false, false, false)]
    [InlineData("https://2852039166/", false, false, false)]
    [InlineData("https://0xa9fea9fe/", false, false, false)]
    // Unspecified addresses (0.0.0.0/8 and ::)
    [InlineData("https://0.0.0.0/", false, false, false)]
    [InlineData("https://0.0.0.0/", false, true, true)]
    [InlineData("https://0.1.2.3/", false, false, false)]
    [InlineData("https://[::]/", false, false, false)]
    [InlineData("https://[::]/", false, true, true)]
    // Carrier-grade NAT 100.64.0.0/10
    [InlineData("https://100.64.0.1/", false, false, false)]
    [InlineData("https://100.64.0.1/", false, true, true)]
    [InlineData("https://100.127.255.254/", false, false, false)]
    [InlineData("https://100.128.0.1/", false, false, true)]
    // IPv6 loopback
    [InlineData("https://[::1]/", false, false, false)]
    [InlineData("https://[::1]/", false, true, false)]
    // IPv6 unique local (fc00::/7) and link-local (fe80::/10)
    [InlineData("https://[fd00::1]/", false, false, false)]
    [InlineData("https://[fd00::1]/", false, true, true)]
    [InlineData("https://[fc00::1]/", false, false, false)]
    [InlineData("https://[fe80::1]/", false, false, false)]
    [InlineData("https://[fe80::1]/", false, true, false)]
    // Public IP literals must pass
    [InlineData("https://8.8.8.8/", false, false, true)]
    [InlineData("https://[::ffff:8.8.8.8]/", false, false, true)]
    public void IsUrlSafe_IpLiteralForms_ClassifiedByAllowFlags(string url, bool allowLocalhost, bool allowPrivateNetworks, bool expected)
    {
        var result = UrlSsrfValidator.IsUrlSafe(url, allowLocalhost, allowPrivateNetworks);

        Assert.Equal(expected, result);
    }
}
