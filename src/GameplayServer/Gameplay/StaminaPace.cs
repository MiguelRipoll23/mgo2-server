namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>How the round's rule changes the way an actor's stamina comes back.</summary>
public enum StaminaPace
{
    /// <summary>The rate every rule has unless it says otherwise.</summary>
    Normal,

    /// <summary>A knocked-out actor comes round far slower: Team Sneaking's defenders.</summary>
    SlowWaking,

    /// <summary>
    /// Stamina and health fill by themselves (<see cref="HealthRefill"/>), and an empty bar
    /// neither knocks out nor kills: Interval.
    /// </summary>
    Practice,
}
