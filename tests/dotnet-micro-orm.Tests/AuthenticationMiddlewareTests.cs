#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using DotnetMicroOrm.Middleware;
using FluentAssertions;
using Xunit;

namespace DotnetMicroOrm.Tests;

public sealed class AuthenticationMiddlewareTests
{
    private const string InvalidKeyCode = "INVALID_API_KEY";

    [Fact]
    public async Task DefaultConstructor_RejectsFormerDemoKey()
    {
        // Arrange
        var middleware = new AuthenticationMiddleware();
        var context = CreateContextWithApiKey("demo-key-12345");
        var nextCalled = false;

        // Act
        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        // Assert
        context.IsHandled.Should().BeTrue();
        context.User.Should().BeNull();
        nextCalled.Should().BeFalse();
        context.ResponseData.Should().BeOfType<ErrorResponse>()
            .Which.Code.Should().Be(InvalidKeyCode);
    }

    [Fact]
    public async Task RegisteredKey_AuthenticatesWithRegisteredUserAndRole()
    {
        // Arrange
        var middleware = new AuthenticationMiddleware();
        middleware.RegisterApiKey("test-key-admin", 7, "admin");
        var context = CreateContextWithApiKey("test-key-admin");
        var nextCalled = false;

        // Act
        await middleware.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        // Assert
        nextCalled.Should().BeTrue();
        context.IsHandled.Should().BeFalse();
        context.User.Should().NotBeNull();
        context.User!.UserId.Should().Be(7);
        context.User.Role.Should().Be("admin");
    }

    [Fact]
    public async Task InitialKeys_AuthenticateWithTheirRoles()
    {
        // Arrange
        var middleware = new AuthenticationMiddleware(
        [
            ("test-key-user", 2, "user")
        ]);
        var context = CreateContextWithApiKey("test-key-user");

        // Act
        await middleware.InvokeAsync(context, _ => Task.CompletedTask);

        // Assert
        context.IsHandled.Should().BeFalse();
        context.User.Should().NotBeNull();
        context.User!.UserId.Should().Be(2);
        context.User.Role.Should().Be("user");
    }

    [Fact]
    public async Task RevokedKey_IsRejectedWithInvalidApiKey()
    {
        // Arrange
        var middleware = new AuthenticationMiddleware();
        middleware.RegisterApiKey("test-key-revoked", 3, "user");
        middleware.RevokeApiKey("test-key-revoked");
        var context = CreateContextWithApiKey("test-key-revoked");

        // Act
        await middleware.InvokeAsync(context, _ => Task.CompletedTask);

        // Assert
        context.IsHandled.Should().BeTrue();
        context.User.Should().BeNull();
        context.ResponseData.Should().BeOfType<ErrorResponse>()
            .Which.Code.Should().Be(InvalidKeyCode);
    }

    private static MiddlewareContext CreateContextWithApiKey(string apiKey)
    {
        var context = new MiddlewareContext();
        context.Metadata["Authorization"] = $"ApiKey {apiKey}";
        return context;
    }
}
