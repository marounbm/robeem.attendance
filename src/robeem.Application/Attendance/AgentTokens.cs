using System.Security.Cryptography;
using System.Text;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Application.Attendance;

/// <summary>
/// An agent's token is <c>rbm_{agentKey}_{secret}</c>: the key names the agent, the secret proves it. Only the SHA-256 of the whole
/// token is stored, and it is compared in constant time.
/// </summary>
public static class AgentTokens
{
    // Checked against when no agent has the key, so a request takes as long whatever is wrong with it.
    private static readonly string NoToken = Hash("no token: nothing can match");

    /// <summary>A new key, a new secret and the token they make.</summary>
    public static (string AgentKey, string Token) Create()
    {
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        return (key, CreateFor(key));
    }

    /// <summary>A new secret under an existing key. Hex, so the one underscore of the token is unambiguous.</summary>
    public static string CreateFor(string agentKey) =>
        $"{AgentProtocol.TokenPrefix}{agentKey}_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))}";

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>The key a token names, or null when it is not shaped like a token.</summary>
    public static string? KeyOf(string? token)
    {
        if (string.IsNullOrEmpty(token) || !token.StartsWith(AgentProtocol.TokenPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = token[AgentProtocol.TokenPrefix.Length..];
        var separator = rest.IndexOf('_', StringComparison.Ordinal);
        return separator is > 0 && separator < rest.Length - 1 ? rest[..separator] : null;
    }

    /// <summary>Whether the token matches the stored hash. A missing hash never matches, but takes as long as one that does not.</summary>
    public static bool Matches(string? storedHash, string token)
    {
        var expected = string.IsNullOrEmpty(storedHash) ? NoToken : storedHash;
        var matches = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(Hash(token)));
        return matches && !string.IsNullOrEmpty(storedHash);
    }
}
