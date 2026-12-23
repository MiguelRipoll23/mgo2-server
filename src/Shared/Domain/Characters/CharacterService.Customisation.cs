using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// The customisation half of the character service: the loadouts and settings a
/// character saves, which the client re-reads on every connect.
/// </summary>
public sealed partial class CharacterService
{
    /// <summary>Lists the saved skill sets of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<CharacterSkillSet>> GetSkillSetsAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.CharacterSkillSets
            .AsNoTracking()
            .Where(skillSet => skillSet.CharacterIdentifier == characterIdentifier)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Replaces the saved skill sets of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="sets">Skill sets to store.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdateSkillSetsAsync(
        int characterIdentifier,
        IEnumerable<CharacterSkillSet> sets,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.CharacterSkillSets
            .Where(skillSet => skillSet.CharacterIdentifier == characterIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (var set in sets)
        {
            set.CharacterIdentifier = characterIdentifier;
            context.CharacterSkillSets.Add(set);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Lists the saved gear sets of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<CharacterGearSet>> GetGearSetsAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.CharacterGearSets
            .AsNoTracking()
            .Where(gearSet => gearSet.CharacterIdentifier == characterIdentifier)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Replaces the saved gear sets of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="sets">Gear sets to store.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdateGearSetsAsync(
        int characterIdentifier,
        IEnumerable<CharacterGearSet> sets,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.CharacterGearSets
            .Where(gearSet => gearSet.CharacterIdentifier == characterIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (var set in sets)
        {
            set.CharacterIdentifier = characterIdentifier;
            context.CharacterGearSets.Add(set);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Lists the chat macros of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<CharacterChatMacro>> GetChatMacrosAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.CharacterChatMacros
            .AsNoTracking()
            .Where(macro => macro.CharacterIdentifier == characterIdentifier)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Replaces the chat macros of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="macros">Macros to store.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdateChatMacrosAsync(
        int characterIdentifier,
        IEnumerable<CharacterChatMacro> macros,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.CharacterChatMacros
            .Where(macro => macro.CharacterIdentifier == characterIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (var macro in macros)
        {
            macro.CharacterIdentifier = characterIdentifier;
            context.CharacterChatMacros.Add(macro);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Lists the host settings a character saved.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<CharacterHostSettings>> GetHostSettingsAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.CharacterHostSettings
            .AsNoTracking()
            .Where(settings => settings.CharacterIdentifier == characterIdentifier)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Finds which of the given characters are dedicated hosts, which are the ones
    /// whose room holds a host seat that is not a player.
    /// <para>
    /// The flag is read off the settings row rather than the room's name: a
    /// gameplay server publishes its room under the name it was configured with,
    /// and the dedicated flag is the fact the server itself states.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifiers">Characters to check.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The identifiers of the characters that are dedicated hosts.</returns>
    public async Task<HashSet<int>> FindDedicatedHostIdentifiersAsync(
        IReadOnlyCollection<int> characterIdentifiers,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifiers.Count == 0)
        {
            return [];
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var identifiers = await context.CharacterHostSettings
            .AsNoTracking()
            .Where(settings => settings.Dedicated
                && settings.Type == HostSettingsType.Value
                && characterIdentifiers.Contains(settings.CharacterIdentifier))
            .Select(settings => settings.CharacterIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. identifiers];
    }

    /// <summary>Creates or replaces the host settings of a dedicated host.</summary>
    /// <remarks>
    /// <para>
    /// <b>It is the row a browsing client's game details are answered from.</b> The
    /// lobby's <c>0x4313</c> reply reads the host character's row for the room's
    /// briefing time, its level-limit base, its per-rule bank and its rotation
    /// (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §1), and a dedicated host never
    /// receives the client's <c>0x4310</c> push that fills the row for a
    /// player-hosted room. A host that wrote only its dedicated flag told every
    /// browser its room briefed for no minutes and played rounds of no length.
    /// </para>
    /// <para>
    /// The row is replaced rather than merged: a dedicated host states every field
    /// it serves, so a value left from an earlier build is a setting nothing here
    /// chose.
    /// </para>
    /// </remarks>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="settings">The whole row to store, as the host's own settings state it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task EnsureDedicatedHostSettingsAsync(
        int characterIdentifier,
        CharacterHostSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.CharacterIdentifier = characterIdentifier;
        settings.Type = HostSettingsType.Value;
        settings.Dedicated = true;

        // Every row the character holds goes, whatever its type: the host is written
        // as one with no earlier row, so a preset or a pushed block kept from an
        // earlier build cannot be the row a browsing client reads its rotation off.
        await using var context = await CreateContextAsync(cancellationToken);
        await context.CharacterHostSettings
            .Where(row => row.CharacterIdentifier == characterIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        context.CharacterHostSettings.Add(settings);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Gives a dedicated host an appearance row when it has none, so the records the
    /// host serves carry a face rather than a zeroed block.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A host character without a row is served as a character with no face.</b>
    /// The lobby writes an empty twenty-seven-byte appearance block for it, the room
    /// list writes every field as zero, and a client reading either has no parts to
    /// build a body from and a voice index of zero to validate — the voice plugin
    /// prints <c>invalid voice id 0</c> and the character never takes a shape. Every
    /// other participant is a player, whose character always has a row, which is why
    /// the symptom follows the host and no one else.
    /// </para>
    /// <para>
    /// The row is only created, never overwritten: a host whose appearance a player
    /// changed keeps that face, and the ones written here are the reference host's
    /// own (see <see cref="DedicatedHostAppearanceUtils"/>).
    /// </para>
    /// </remarks>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns><c>true</c> when the row was missing and has been written.</returns>
    public async Task<bool> EnsureDedicatedHostAppearanceAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);

        var present = await context.CharacterAppearances
            .AnyAsync(row => row.CharacterIdentifier == characterIdentifier, cancellationToken);
        if (present)
        {
            return false;
        }

        var appearance = new CharacterAppearance { CharacterIdentifier = characterIdentifier };
        DedicatedHostAppearanceUtils.Apply(appearance);
        context.CharacterAppearances.Add(appearance);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Finds the settings a set of characters saved, one row per character.
    /// <para>
    /// The event-host rules ask what each candidate room's host is running, and
    /// asking that one room at a time would put a query inside a loop over every
    /// room in the deployment. The row per character is the one of type
    /// <see cref="HostSettingsType.Value"/>, which is the settings the host last
    /// pushed rather than one of the presets that sit beside it.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifiers">Characters to ask about.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The settings row of each character that has one, keyed by character.</returns>
    public async Task<Dictionary<int, CharacterHostSettings>> FindHostSettingsAsync(
        IEnumerable<int> characterIdentifiers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(characterIdentifiers);

        var identifiers = characterIdentifiers.Distinct().ToList();
        if (identifiers.Count == 0)
        {
            return [];
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var rows = await context.CharacterHostSettings
            .AsNoTracking()
            .Where(settings => identifiers.Contains(settings.CharacterIdentifier)
                && settings.Type == HostSettingsType.Value)
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(row => row.CharacterIdentifier);
    }

    /// <summary>Replaces the host settings of one game type for a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="type">Game type the settings apply to.</param>
    /// <param name="settings">Host settings entity to store.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdateHostSettingsAsync(
        int characterIdentifier,
        short type,
        CharacterHostSettings settings,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.CharacterHostSettings
            .Where(row => row.CharacterIdentifier == characterIdentifier && row.Type == type)
            .ExecuteDeleteAsync(cancellationToken);

        settings.CharacterIdentifier = characterIdentifier;
        settings.Type = type;
        context.CharacterHostSettings.Add(settings);

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Returns the gameplay options of a character, or <c>null</c> when it has never
    /// stored any — which is a different state from having stored the defaults.
    /// </summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<CharacterGameplayOptions?> GetGameplayOptionsAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.CharacterGameplayOptions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                options => options.CharacterIdentifier == characterIdentifier,
                cancellationToken);
    }

    /// <summary>
    /// Stores the gameplay options of a character, replacing every row it has: the
    /// write-back the client sends is the whole of its settings, so a merge would keep
    /// a setting the player had just cleared.
    /// </summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="options">Settings to store.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdateGameplayOptionsAsync(
        int characterIdentifier,
        CharacterGameplayOptions options,
        CancellationToken cancellationToken = default)
    {
        options.CharacterIdentifier = characterIdentifier;

        await using var context = await CreateContextAsync(cancellationToken);
        await context.CharacterGameplayOptions
            .Where(row => row.CharacterIdentifier == characterIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        context.CharacterGameplayOptions.Add(options);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Stores the list preferences of a character.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="listPreferences">Block the client wrote back.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdateListPreferencesAsync(
        int characterIdentifier,
        byte[] listPreferences,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.Characters
            .Where(character => character.Identifier == characterIdentifier)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(character => character.ListPreferences, listPreferences),
                cancellationToken);
    }
}
