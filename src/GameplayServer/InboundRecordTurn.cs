namespace Mgo2Server.GameplayServer;

/// <summary>What the order of its channel makes of a record that arrived.</summary>
public enum InboundRecordTurn
{
    /// <summary>It is read now: the next of its channel, or a record without a place on one.</summary>
    Now,

    /// <summary>It has been read before: its handler sees it, and it is not relayed again.</summary>
    Copy,

    /// <summary>It is ahead of a missing record, and waits for it.</summary>
    Later,
}
