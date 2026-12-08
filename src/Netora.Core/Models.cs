namespace Netora.Core;

/// <summary>Bytes received (downloaded) and sent (uploaded).</summary>
public readonly record struct Traffic(long Received, long Sent)
{
    public static readonly Traffic Zero = new(0, 0);
    public long Total => Received + Sent;
    public bool IsZero => Received == 0 && Sent == 0;
    public static Traffic operator +(Traffic a, Traffic b) => new(a.Received + b.Received, a.Sent + b.Sent);
    public static Traffic operator -(Traffic a, Traffic b) => new(a.Received - b.Received, a.Sent - b.Sent);
}

public enum ConnectionKind { WiFi, Ethernet, Cellular, Other, None }

/// <summary>The network the PC is currently using. <see cref="Key"/> is stable across sessions.</summary>
public sealed record NetworkInfo(string Key, string Name, ConnectionKind Kind, bool IsMetered)
{
    public static readonly NetworkInfo Offline = new("none", "Offline", ConnectionKind.None, false);
    public bool IsConnected => Kind != ConnectionKind.None;
}

public sealed record AppTotal(string Key, string Name, Traffic Traffic);

public sealed record NetworkTotal(string Key, string Name, ConnectionKind Kind, Traffic Traffic, DateTimeOffset LastSeen);

public sealed record DayTotal(DateOnly Day, Traffic Traffic);

public sealed record NetworkRecord(string Key, string Name, string? CustomName, ConnectionKind Kind,
                                   DateTimeOffset FirstSeen, DateTimeOffset LastSeen)
{
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? Name : CustomName!;
}
