using RtmpSharp.Net;

namespace Amberline.Beta2009;

/// <summary>
/// A player: Name is what the others see, Login what the player types in the menu and never shown to others. The client expects internal names of the form "sum" and a number, and uses them as chat addresses.
/// </summary>
internal sealed record Account(int Id, string Name, string Login)
{
    public const string InternalPrefix = "sum";

    public const int FirstSummonerId = 1000;

    public double SummonerId => FirstSummonerId + Id;
    public string InternalName => InternalPrefix + Id;
}

/// <summary>One login of an account. An account has one at most: a new login ends the previous one.</summary>
internal sealed class Session(Account account, RtmpClient client, string? token = null)
{
    public Account Account { get; } = account;
    public RtmpClient Client { get; } = client;
    /// <summary>What the client uses instead of its password, for the message channel and for the chat.</summary>
    public string Token { get; } = token ?? Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    /// <summary>The client asked for the messages of the server, on this connection.</summary>
    public bool Listens { get; set; }
    /// <summary>The client is closing: it said that it wants no more messages.</summary>
    public bool IsLeaving { get; set; }
    public string Channel => $"session-{Token}-clientId-{Account.Id}";
}
