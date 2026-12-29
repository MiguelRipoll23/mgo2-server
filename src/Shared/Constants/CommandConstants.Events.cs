namespace Mgo2Server.Shared.Constants;

/// <summary>
/// Command identifiers of the event subsystem — Survival (lobby subtype 4),
/// Tournament (3) and Tournament registration (10). They are split from the
/// rest of the gameplay lobby because the family is served by its own domain.
/// <para>
/// The block is post-launch content: the client is wired to parse every reply
/// here, but the server answered none of it before this domain existed. Sized
/// layouts live with the codecs; this file is only the index.
/// </para>
/// </summary>
public static partial class CommandConstants
{
    // Event information and team-create framing -----------------------------

    /// <summary>Returns the event information for the connected lobby's selector.</summary>
    public const ushort GetEventInformation = 0x4908;

    /// <summary>Carries the 905-byte event information record.</summary>
    public const ushort GetEventInformationResult = 0x4909;

    /// <summary>Returns the event information for one cached event identifier.</summary>
    public const ushort GetEventInformationById = 0x4904;

    /// <summary>Carries the 905-byte event information record for one identifier.</summary>
    public const ushort GetEventInformationByIdResult = 0x4905;

    /// <summary>
    /// Asks for the team-creation card the client prefills its Create Team
    /// screen with: the request is empty and the reply is the set of fields the
    /// screen opens with.
    /// <para>
    /// In the 1.36 client this identifier has exactly one sender, the wrapper at
    /// <c>0xF18688</c> whose <c>li r4,0x4348</c> sits at <c>0xF186F0</c>, and that
    /// wrapper is banked with the event and team requests (<c>0x49B0</c>,
    /// <c>0x4984</c>, <c>0x4980</c>, <c>0x4914</c>, <c>0x49D0</c>, <c>0x49A0</c>) —
    /// the room requests all live a bank earlier, in the <c>0xF0E2xx</c>-
    /// <c>0xF12xxx</c> range. It writes no field between the identifier and the
    /// send, which is what makes the request empty, and the reply parser reads a
    /// result, a 16-byte name and a 128-byte comment.
    /// </para>
    /// <para>
    /// The "host pass" name the disc build's notes give this identifier is the
    /// reference server's own, marked there as unadopted, comes from a binary in
    /// which the sender is dead code, and is contradicted by that same parser,
    /// which reads a descriptive card rather than a host-transfer acknowledgement.
    /// </para>
    /// </summary>
    public const ushort GetTeamCreateInformation = 0x4348;

    /// <summary>Carries the team-creation card, or the absence of one.</summary>
    public const ushort GetTeamCreateInformationResult = 0x4349;

    // Survival battle list --------------------------------------------------

    /// <summary>Requests the Survival battle list.</summary>
    public const ushort GetSurvivalBattleList = 0x4E00;

    /// <summary>Opens the Survival battle-list reply stream.</summary>
    public const ushort GetSurvivalBattleListStart = 0x4E10;

    /// <summary>Carries one team row of the Survival battle list.</summary>
    public const ushort GetSurvivalBattleListPage = 0x4E11;

    /// <summary>Closes the Survival battle-list reply stream.</summary>
    public const ushort GetSurvivalBattleListEnd = 0x4E12;

    /// <summary>Requests the detail of one listed battle team.</summary>
    public const ushort GetBattleTeamInformation = 0x49B0;

    /// <summary>Carries one listed battle team's detail.</summary>
    public const ushort GetBattleTeamInformationResult = 0x49B1;

    // Teams -----------------------------------------------------------------

    /// <summary>Creates an event team.</summary>
    public const ushort CreateEventTeam = 0x4910;

    /// <summary>Carries the created team's active-game snapshot.</summary>
    public const ushort CreateEventTeamResult = 0x4911;

    /// <summary>Joins an event team.</summary>
    public const ushort JoinEventTeam = 0x4912;

    /// <summary>Carries the joined team's active-game snapshot.</summary>
    public const ushort JoinEventTeamResult = 0x4913;

    /// <summary>Disbands a team, or leaves one.</summary>
    public const ushort LeaveEventTeam = 0x4914;

    /// <summary>Carries the result of a disband or leave.</summary>
    public const ushort LeaveEventTeamResult = 0x4915;

    /// <summary>Records a team member's entry decision.</summary>
    public const ushort SetEventEntryDecision = 0x4930;

    /// <summary>Carries the result of an entry decision.</summary>
    public const ushort SetEventEntryDecisionResult = 0x4931;

    /// <summary>Lists the joinable teams of the lobby.</summary>
    public const ushort GetEventTeamList = 0x4980;

    /// <summary>Opens the joinable team-list reply stream.</summary>
    public const ushort GetEventTeamListStart = 0x4981;

    /// <summary>Carries one joinable team row.</summary>
    public const ushort GetEventTeamListPage = 0x4982;

    /// <summary>Closes the joinable team-list reply stream.</summary>
    public const ushort GetEventTeamListEnd = 0x4983;

    /// <summary>Requests the detail of one joinable team.</summary>
    public const ushort GetEventTeamDetails = 0x4984;

    /// <summary>Carries one joinable team's detail.</summary>
    public const ushort GetEventTeamDetailsResult = 0x4985;

    // Invitations -----------------------------------------------------------

    /// <summary>Invites characters to the sender's team.</summary>
    public const ushort InviteEventTeamMembers = 0x49C0;

    /// <summary>Delivers an invitation notification to a client.</summary>
    public const ushort InviteEventTeamMembersResult = 0x49C1;

    /// <summary>Answers an invitation.</summary>
    public const ushort AnswerEventTeamInvitation = 0x49C2;

    /// <summary>Carries the result of answering an invitation.</summary>
    public const ushort AnswerEventTeamInvitationResult = 0x49C3;

    /// <summary>Reports the invitation state the client is displaying.</summary>
    public const ushort ReportEventInvitationStatus = 0x49C7;

    /// <summary>Carries the result of an invitation status report.</summary>
    public const ushort ReportEventInvitationStatusResult = 0x49C8;

    // Entry, cancellation and assignment ------------------------------------

    /// <summary>Enters an event, or cancels a Survival entry.</summary>
    public const ushort EnterEvent = 0x4A25;

    /// <summary>Carries the result of an entry or cancellation.</summary>
    public const ushort EnterEventResult = 0x4A26;

    /// <summary>Requests the active-game snapshot of the sender's team.</summary>
    public const ushort GetActiveGameSnapshot = 0x4986;

    /// <summary>Carries the active-game snapshot.</summary>
    public const ushort GetActiveGameSnapshotResult = 0x4987;

    /// <summary>Confirms an active-game assignment.</summary>
    public const ushort ConfirmActiveGameAssignment = 0x491B;

    /// <summary>Carries the result of an assignment confirmation.</summary>
    public const ushort ConfirmActiveGameAssignmentResult = 0x491C;

    /// <summary>Clears the active team because its leader is no longer present.</summary>
    public const ushort EventTeamLeaderAbsent = 0x491D;

    /// <summary>Removes an event game entry or reservation.</summary>
    public const ushort RemoveEventGameEntry = 0x4992;

    /// <summary>Carries the result of removing a game entry.</summary>
    public const ushort RemoveEventGameEntryResult = 0x4993;

    /// <summary>Requests the detail of an assigned or reserved game.</summary>
    public const ushort GetAssignedGameDetail = 0x4F08;

    /// <summary>Carries an assigned or reserved game's detail.</summary>
    public const ushort GetAssignedGameDetailResult = 0x4F09;

    /// <summary>Requests the member information of an assigned game.</summary>
    public const ushort GetAssignedMemberInformation = 0x4F17;

    /// <summary>Carries the member information of an assigned game.</summary>
    public const ushort GetAssignedMemberInformationResult = 0x4F18;

    /// <summary>Reserves a Tournament registration place.</summary>
    public const ushort ReserveTournamentEntry = 0x4F00;

    /// <summary>Carries the result of a Tournament reservation.</summary>
    public const ushort ReserveTournamentEntryResult = 0x4F01;

    // Event list and detail -------------------------------------------------

    /// <summary>Lists the events of the connected lobby.</summary>
    public const ushort GetEventList = 0x4A40;

    /// <summary>Opens the event-list reply stream.</summary>
    public const ushort GetEventListStart = 0x4A41;

    /// <summary>Carries one event-list row.</summary>
    public const ushort GetEventListPage = 0x4A42;

    /// <summary>Closes the event-list reply stream.</summary>
    public const ushort GetEventListEnd = 0x4A43;

    /// <summary>Pushes a Tournament's entrant count, rounds and current round.</summary>
    public const ushort EventTournamentUpdate = 0x4A01;

    /// <summary>
    /// Opens the reply stream that fills one event record's entrant table. It is
    /// a different list from <see cref="GetEventListStart"/>: this one belongs to
    /// the event a connection has open rather than to the browse list.
    /// </summary>
    public const ushort EventEntrantListStart = 0x4A10;

    /// <summary>Carries one entrant-table row.</summary>
    public const ushort EventEntrantListPage = 0x4A11;

    /// <summary>Closes the entrant-table reply stream.</summary>
    public const ushort EventEntrantListEnd = 0x4A12;

    /// <summary>Requests the detail of one event.</summary>
    public const ushort GetEventDetail = 0x4A30;

    /// <summary>Carries the Survival event detail.</summary>
    public const ushort GetEventDetailResult = 0x4A31;

    /// <summary>
    /// Opens the entrant table behind <see cref="GetEventDetailResult"/>. The
    /// client takes the closing record only once this one opened the table.
    /// </summary>
    public const ushort GetEventDetailEntrantListStart = 0x4A32;

    /// <summary>
    /// Closes that entrant table, and is what completes the client's wait for the
    /// detail: the detail record alone only ends the wait when it is a refusal.
    /// </summary>
    public const ushort GetEventDetailEntrantListEnd = 0x4A34;

    /// <summary>
    /// Syncs the event view state the client is showing. Its success body is
    /// unrecovered, so it is answered as a known-but-unimplemented screen rather
    /// than left for the generic no-handler reply.
    /// </summary>
    public const ushort SyncEventViewState = 0x49D0;

    /// <summary>Carries the result of syncing the event view state.</summary>
    public const ushort SyncEventViewStateResult = 0x49D1;

    // Server-pushed notifications -------------------------------------------

    /// <summary>Pushes an added team participant to every member.</summary>
    public const ushort EventParticipantAdded = 0x4918;

    /// <summary>Pushes a removed team participant to every member.</summary>
    public const ushort EventParticipantRemoved = 0x4919;

    /// <summary>Pushes a changed participant decision to every member.</summary>
    public const ushort EventParticipantDecision = 0x4932;

    /// <summary>Warns a member that its team is about to go: "Team will be disbanded shortly."</summary>
    public const ushort EventTeamDisbandNotice = 0x49B5;

    /// <summary>Clears the active team on every remaining member.</summary>
    public const ushort EventTeamCleared = 0x491A;

    /// <summary>Pushes a formed Survival match to both teams.</summary>
    public const ushort EventMatchFound = 0x4E20;

    /// <summary>
    /// Ends a Survival team's run in a loss. 1.36 raises UI event 49: the
    /// "streak now stands / ends at %d wins" modal, then team entry again.
    /// </summary>
    public const ushort EventMatchLoserReturn = 0x4E21;

    /// <summary>
    /// Sends the winning Survival team on to its next match. 1.36 raises UI
    /// event 48: "Match #%d has ended. Please wait until the next match begins."
    /// </summary>
    public const ushort EventMatchWinnerContinue = 0x4E22;

    /// <summary>
    /// Ends a Survival run on its final win and clears the client's event record.
    /// 1.36 raises UI event 50: "The final match has ended. You have set a new
    /// record of %d wins in a row."
    /// </summary>
    public const ushort EventStateUpdate = 0x4E23;

    /// <summary>
    /// Tells a Tournament team it has played all of its matches. Same 19-byte
    /// event-state record as <see cref="EventMatchLoserReturn"/>'s siblings plus
    /// the event identifier <see cref="ActiveEventStart"/> opened; 1.36 raises UI
    /// event 36: "Good job. Your team has finished all of its matches." and the
    /// team's placing.
    /// </summary>
    public const ushort EventTeamFinished = 0x4A29;

    /// <summary>
    /// Serves <see cref="EventMatchFound"/>'s sibling card: the two teams of the
    /// next match, written into the same shared record. It is a carry of the
    /// pairing rather than a distinct announcement.
    /// </summary>
    public const ushort EventNextMatchCard = 0x4A13;

    /// <summary>Starts the assigned active event in the client.</summary>
    public const ushort ActiveEventStart = 0x4A00;

    /// <summary>Pushes one round of the bracket and the entrant status column.</summary>
    public const ushort EventRoundResult = 0x4A20;

    /// <summary>Pushes the whole bracket, one row per round.</summary>
    public const ushort EventBracketState = 0x4A21;

    /// <summary>Pushes the final standings and the reward a team was paid.</summary>
    public const ushort EventFinalStandings = 0x4A28;

    /// <summary>Initialises the assigned event game in the client.</summary>
    public const ushort EventGameInitialize = 0x43F0;

    /// <summary>Initialises the assigned event game for its host.</summary>
    public const ushort EventGameHostInitialize = 0x43F1;

    /// <summary>
    /// Ready acknowledgement that opens the assignment sequence, written under
    /// the same wire id as <see cref="LeaveEventTeamResult"/>. It carries a zero
    /// result and is written before the unsolicited assignment snapshot, because
    /// the client will not consume that snapshot while a team operation is still
    /// pending; it doubles as the team-record reset the snapshot fills.
    /// </summary>
    public const ushort EventAssignmentReady = 0x4915;

    /// <summary>
    /// Tells a team which room its match was given. The room is written into the
    /// team record's deployed-room word (1.36 <c>team+0x29C</c>), which is the
    /// word the Survival screen reads off its copy of that record to fetch the
    /// room and enter it; the parser also caches the room and appends it to its
    /// list of rooms to enter.
    /// </summary>
    public const ushort EventTeamGameAssigned = 0x4961;

    // Screens whose success body is unknown --------------------------------

    /// <summary>A directly reachable Survival screen whose body is unrecovered.</summary>
    public const ushort GetSurvivalAdjacentList = 0x49E0;

    /// <summary>Carries the result of <see cref="GetSurvivalAdjacentList"/>.</summary>
    public const ushort GetSurvivalAdjacentListResult = 0x49E1;

    /// <summary>
    /// Opens a Tournament team to solo players, from the team menu. Body: event, team and a
    /// one (<c>0xF1F1B4</c>); on a zero result the client sets the team's option <c>0x08</c>.
    /// </summary>
    public const ushort AcceptSoloPlayers = 0x4F13;

    /// <summary>Carries the result of <see cref="AcceptSoloPlayers"/>.</summary>
    public const ushort AcceptSoloPlayersResult = 0x4F14;

    /// <summary>
    /// A team-leader action, not an event detail (that is <see cref="GetEventInformationById"/>).
    /// Body: <c>u32, u8</c>, sent only by the team's leader (<c>0xF1A3B0</c>); the
    /// <c>0x4921</c> reply is a lone result.
    /// </summary>
    public const ushort GetEventAdjacentDetail = 0x4920;

    /// <summary>Carries the result of <see cref="GetEventAdjacentDetail"/>.</summary>
    public const ushort GetEventAdjacentDetailResult = 0x4921;

    /// <summary>A directly reachable Survival screen whose body is unrecovered.</summary>
    public const ushort GetEventAdjacentState = 0x4923;

    /// <summary>Carries the result of <see cref="GetEventAdjacentState"/>.</summary>
    public const ushort GetEventAdjacentStateResult = 0x4924;

    /// <summary>
    /// Withdraws the player from the Tournament, sent once "Now withdrawing from the
    /// Tournament" is confirmed (<c>0xF1F2E4</c>). Body: the event, <c>u32</c>.
    /// </summary>
    public const ushort WithdrawFromTournament = 0x4F02;

    /// <summary>Carries the result of <see cref="WithdrawFromTournament"/>.</summary>
    public const ushort WithdrawFromTournamentResult = 0x4F03;

    /// <summary>A directly reachable Survival screen whose body is unrecovered.</summary>
    public const ushort GetEventAdjacentTeam = 0x49A0;

    /// <summary>Carries the result of <see cref="GetEventAdjacentTeam"/>.</summary>
    public const ushort GetEventAdjacentTeamResult = 0x49A1;
}
