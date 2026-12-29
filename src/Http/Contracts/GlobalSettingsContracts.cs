using Mgo2Server.Shared.Domain.GlobalSettings;

namespace Mgo2Server.Http.Contracts;

/// <summary>Reply listing the settings of the whole game.</summary>
/// <param name="Settings">Every setting as it stands.</param>
public sealed record GlobalSettingsListContract(IReadOnlyList<GlobalSettingState> Settings);

/// <summary>A staff member's change to the settings of the whole game, relayed by the web.</summary>
/// <param name="AccountIdentifier">Account of the signed-in staff member who made the change.</param>
/// <param name="Settings">Setting name to whether it is on; a setting left out stays as it is.</param>
public sealed record GlobalSettingsUpdateRequest(int AccountIdentifier, Dictionary<string, bool>? Settings);
