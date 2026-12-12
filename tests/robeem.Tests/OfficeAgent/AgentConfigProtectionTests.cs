using System.Text;
using robeem.Agent;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>The configuration of a package is sealed: unreadable as text, and not accepted if it was changed or is not one.</summary>
public sealed class AgentConfigProtectionTests
{
    private static readonly byte[] Json = Encoding.UTF8.GetBytes("""{ "Agent": { "Token": "rbm_key1_secret" } }""");

    [Fact]
    public void WhatIsProtected_IsOpenedAgain_AndIsNotReadableText()
    {
        var sealedBytes = AgentConfigProtection.Protect(Json);

        Assert.Equal(Json, AgentConfigProtection.Unprotect(sealedBytes));
        Assert.True(AgentConfigProtection.IsPackageFormat(sealedBytes));
        Assert.DoesNotContain("rbm_key1_secret", Encoding.UTF8.GetString(sealedBytes), StringComparison.Ordinal);
        Assert.DoesNotContain("Token", Encoding.UTF8.GetString(sealedBytes), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSameConfigurationIsSealedDifferentlyEachTime()
    {
        Assert.NotEqual(AgentConfigProtection.Protect(Json), AgentConfigProtection.Protect(Json));
    }

    [Fact]
    public void AChangedFile_IsNotAccepted_AndTheErrorSaysNothingOfIt()
    {
        var sealedBytes = AgentConfigProtection.Protect(Json);
        sealedBytes[^1] ^= 0x01;

        var error = Assert.Throws<InvalidDataException>(() => AgentConfigProtection.Unprotect(sealedBytes));

        Assert.Equal(AgentConfigProtection.CannotOpen, error.Message);
        Assert.DoesNotContain("rbm_", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("RBMC")]
    [InlineData("RBMC\u0001 too short")]
    [InlineData("{ \"Agent\": { \"Token\": \"rbm_key1_secret\" } }")]
    public void ATruncatedOrForeignFile_IsNotAccepted(string content)
    {
        var error = Assert.Throws<InvalidDataException>(() => AgentConfigProtection.Unprotect(Encoding.UTF8.GetBytes(content)));

        Assert.Equal(AgentConfigProtection.CannotOpen, error.Message);
    }

    [Fact]
    public void AnUnknownVersion_IsNotAccepted()
    {
        var sealedBytes = AgentConfigProtection.Protect(Json);
        sealedBytes[AgentConfigProtection.PackageMagic.Length] = 9;

        Assert.Throws<InvalidDataException>(() => AgentConfigProtection.Unprotect(sealedBytes));
    }

    [Fact]
    public void ACopySealedToThisComputer_IsOpenedByTheAgent_OnWindowsOnly()
    {
        var copy = AgentConfigFile.Seal(Json, toThisComputer: true);

        Assert.Equal(Json, AgentConfigFile.Open(copy));
        Assert.Equal(OperatingSystem.IsWindows(), copy.AsSpan().StartsWith(AgentConfigFile.MachineMagic));
        Assert.DoesNotContain("rbm_key1_secret", Encoding.UTF8.GetString(copy), StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyNotSealedByThisComputer_IsRefused_WithTheSameWords()
    {
        // On Windows it is not what the machine's data protection made; elsewhere there is no such copy at all.
        byte[] machineCopy = [.. AgentConfigFile.MachineMagic, 1, 2, 3];

        Assert.Equal(AgentConfigProtection.CannotOpen, Assert.Throws<InvalidDataException>(() => AgentConfigFile.Open(machineCopy)).Message);
    }
}
