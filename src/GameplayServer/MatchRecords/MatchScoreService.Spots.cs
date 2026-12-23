namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>The discoveries of the sneaking rules (<see cref="Rules.SneakingDiscoveryService"/>).</summary>
public sealed partial class MatchScoreService
{
    /// <summary>Counts a discovery of Snake.</summary>
    /// <param name="discoverer">The slot that discovered Snake.</param>
    /// <param name="snake">Snake's slot.</param>
    /// <param name="firstOfLife">Whether it is the first of Snake's current life.</param>
    public void NoteSnakeSpotted(byte discoverer, byte snake, bool firstOfLife)
    {
        var row = RowOf(discoverer);
        row.SnakeSpotted++;
        Queue(discoverer, MatchScoreboardFramesUtils.SnakeSpottedBit, row.SnakeSpotted);
        if (firstOfLife)
        {
            row.SnakeFirstSpots++;
            Queue(discoverer, MatchScoreboardFramesUtils.SnakeFirstSpotsBit, row.SnakeFirstSpots);
        }

        var spotted = RowOf(snake);
        spotted.TimesSpottedAsSnake++;
        Queue(snake, MatchScoreboardFramesUtils.TimesSpottedAsSnakeBit, spotted.TimesSpottedAsSnake);
    }

    /// <summary>Counts a discovery of Team Sneaking's sneaking team.</summary>
    /// <param name="discoverer">The defender's slot.</param>
    /// <param name="sneaker">The slot whose hit gave the team away.</param>
    public void NoteEnemySpotted(byte discoverer, byte sneaker)
    {
        var row = RowOf(discoverer);
        row.EnemiesSpotted++;
        Queue(discoverer, MatchScoreboardFramesUtils.EnemiesSpottedBit, row.EnemiesSpotted);
        QueueScore(discoverer, row);

        var spotted = RowOf(sneaker);
        spotted.TimesSpotted++;
        Queue(sneaker, MatchScoreboardFramesUtils.TimesSpottedBit, spotted.TimesSpotted);
    }
}
