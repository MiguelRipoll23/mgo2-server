namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The pacing a pairing sweep applies to the teams in its field.
/// <para>
/// The client drops a matchmaking screen that replaces the previous one too
/// quickly, so every step is measured from the moment the team was last told
/// something: a team is paired only once its "entered" screen has been up for
/// <see cref="PhraseGap"/>, and a team still alone after
/// <see cref="BotFallback"/> is paired with bots instead of waiting for a human.
/// </para>
/// </summary>
/// <param name="PhraseGap">Shortest time a matchmaking screen is left on screen.</param>
/// <param name="BotFallback">How long a lone team waits for a human opponent.</param>
public readonly record struct EventMatchmakingTiming(TimeSpan PhraseGap, TimeSpan BotFallback);
