namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>The statistics one host-reported round contributes to a character.</summary>
public sealed record RoundStatistics
{
    /// <summary>Kills.</summary>
    public int Kills { get; init; }

    /// <summary>Deaths.</summary>
    public int Deaths { get; init; }

    /// <summary>Rounds won.</summary>
    public int Wins { get; init; }

    /// <summary>Stuns delivered.</summary>
    public int Stuns { get; init; }

    /// <summary>Stuns received.</summary>
    public int StunsReceived { get; init; }

    /// <summary>Friendly-fire stuns delivered.</summary>
    public int StunsFriendly { get; init; }

    /// <summary>Headshot kills.</summary>
    public int HeadshotKills { get; init; }

    /// <summary>Headshot deaths.</summary>
    public int HeadshotDeaths { get; init; }

    /// <summary>Headshot stuns delivered.</summary>
    public int HeadshotStuns { get; init; }

    /// <summary>Headshot stuns received.</summary>
    public int HeadshotStunsReceived { get; init; }

    /// <summary>Lock-on kills.</summary>
    public int LockKills { get; init; }

    /// <summary>Lock-on deaths.</summary>
    public int LockDeaths { get; init; }

    /// <summary>Lock-on stuns delivered.</summary>
    public int LockStuns { get; init; }

    /// <summary>Lock-on stuns received.</summary>
    public int LockStunsReceived { get; init; }

    /// <summary>Consecutive kills achieved in the round.</summary>
    public int ConsecutiveKills { get; init; }

    /// <summary>Score earned.</summary>
    public int Score { get; init; }

    /// <summary>Seconds played.</summary>
    public int Time { get; init; }

    /// <summary>Experience earned.</summary>
    public int Experience { get; init; }

    /// <summary>Whether the round was aborted.</summary>
    public bool Aborted { get; init; }

    /// <summary>Game mode the round was played in.</summary>
    public int GameMode { get; init; }
}
