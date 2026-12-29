using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Shop;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// What the room announces about a character from its saved rows.
/// </summary>
/// <param name="Appearance">The saved appearance, or null when the character has none.</param>
/// <param name="EquippedSkills">The equipped skills, or null when none are saved.</param>
/// <param name="Experience">The saved experience, or null when the character is not found.</param>
/// <param name="ClanIdentifier">The character's clan, or zero for none.</param>
/// <param name="Skins">The weapon and cardboard box skins it has on, by skin table position.</param>
public sealed record CharacterProfile(
    CharacterAppearance? Appearance,
    CharacterEquippedSkill? EquippedSkills,
    int? Experience,
    int ClanIdentifier,
    IReadOnlyDictionary<int, int> Skins)
{
    /// <summary>A character the room knows nothing about.</summary>
    public static readonly CharacterProfile Empty = new(null, null, null, 0, new Dictionary<int, int>());
}

/// <summary>
/// Holds each character's saved profile in memory, loaded when its peer's handshake
/// arrives, so the join and every loadout burst after it read no rows.
/// </summary>
/// <remarks>
/// <para>
/// <b>Loaded with the session, the way a game server loads a player.</b> The handshake
/// names the character before anything else of the join arrives, so its profile is read
/// then (<see cref="Prefetch"/>), beside the rest of the handshake exchange. By the time
/// the profile record asks for a roster entry, and every time the room's settings burst
/// names the player again, the copy is already here. A peer that handshakes again is
/// read again, because the player may have changed skills or appearance in the lobby
/// between two rooms.
/// </para>
/// <para>
/// <b>One read per character in flight.</b> A caller that asks while the read runs gets
/// that read. A read that fails in part is handed to the caller that was waiting for it
/// but not kept, so the next caller reads again rather than keeping a gap.
/// </para>
/// </remarks>
/// <param name="characters">Owner of the character rows.</param>
/// <param name="shop">Owner of the skins a character has on.</param>
/// <param name="logger">Logger a failed read is reported to.</param>
public sealed class CharacterProfileCacheService(
    CharacterService characters,
    ShopInventoryService shop,
    ILogger<CharacterProfileCacheService> logger)
{
    /// <summary>How many characters are kept before the copies no longer in use are let go.</summary>
    public const int Capacity = 256;

    private readonly Dictionary<int, (Task<CharacterProfile> Read, long Version)> profiles = [];
    private long version;

    /// <summary>Starts reading a character's profile again, without waiting for it.</summary>
    /// <param name="characterIdentifier">The character, as its handshake names it.</param>
    public void Prefetch(uint characterIdentifier)
    {
        if (characterIdentifier is 0 or > int.MaxValue)
        {
            return;
        }

        var key = (int)characterIdentifier;
        if (profiles.TryGetValue(key, out var running) && !running.Read.IsCompleted)
        {
            return;
        }

        Start(key);
    }

    /// <summary>
    /// A character's profile: the copy held, the read running, or a read started now.
    /// </summary>
    /// <param name="characterIdentifier">The character.</param>
    public Task<CharacterProfile> GetAsync(int characterIdentifier)
    {
        if (characterIdentifier <= 0)
        {
            return Task.FromResult(CharacterProfile.Empty);
        }

        return profiles.TryGetValue(characterIdentifier, out var known) ? known.Read : Start(characterIdentifier);
    }

    private Task<CharacterProfile> Start(int characterIdentifier)
    {
        if (profiles.Count >= Capacity)
        {
            foreach (var key in profiles.Where(entry => entry.Value.Read.IsCompleted).Select(entry => entry.Key).ToList())
            {
                profiles.Remove(key);
            }
        }

        var started = ++version;
        var read = ReadAsync(characterIdentifier, started);
        profiles[characterIdentifier] = (read, started);
        return read;
    }

    private async Task<CharacterProfile> ReadAsync(int characterIdentifier, long started)
    {
        var appearanceRead = Attempt(() => characters.GetAppearanceAsync(characterIdentifier), "appearance");
        var skillsRead = Attempt(() => characters.GetEquippedSkillsAsync(characterIdentifier), "equipped skills");
        var characterRead = Attempt(() => characters.FindByIdAsync(characterIdentifier), "character row");
        var clanRead = Attempt(() => characters.GetClanInformationAsync(characterIdentifier), "clan");
        var skinsRead = Attempt<Dictionary<int, int>>(
            async () => await shop.GetSkinValuesAsync(characterIdentifier),
            "skins");

        var appearance = await appearanceRead;
        var skills = await skillsRead;
        var character = await characterRead;
        var clan = await clanRead;
        var skins = await skinsRead;
        var profile = new CharacterProfile(
            appearance.Value,
            skills.Value,
            character.Value?.Experience,
            clan.Value?.ClanIdentifier ?? 0,
            skins.Value ?? []);

        if (!(appearance.Read && skills.Read && character.Read && clan.Read && skins.Read)
            && profiles.TryGetValue(characterIdentifier, out var held)
            && held.Version == started)
        {
            profiles.Remove(characterIdentifier);
        }

        return profile;

        async Task<(T? Value, bool Read)> Attempt<T>(Func<Task<T?>> read, string part)
            where T : class
        {
            try
            {
                return (await read(), true);
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "The {Part} of character {CharacterId} could not be read; the room announces it without",
                    part,
                    characterIdentifier);
                return (null, false);
            }
        }
    }
}
