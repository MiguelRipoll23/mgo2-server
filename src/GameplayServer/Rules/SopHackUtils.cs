using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>Reads out of a player's partner motions the ones that hack an enemy's SOP, and for how long.</summary>
/// <remarks>
/// The game's host has two of them. A hold hacks in either of two motions, once per hold
/// (ELF <c>0x856BC0</c> and <c>0x85A240</c>), for a time the skills decide (the table at
/// <c>0xFDCD70</c>). Scanning a stunned enemy hacks as the motion starts
/// (<c>0x898618</c>), always for the longest time.
/// </remarks>
public static class SopHackUtils
{
    /// <summary>Milliseconds a hack lasts by skill difference: none, 30, 60 and 90 seconds.</summary>
    private static readonly int[] DurationMilliseconds = [0, 30_000, 60_000, 90_000];

    /// <summary>Milliseconds a scan of a stunned enemy hacks for.</summary>
    public static int ScanMilliseconds => DurationMilliseconds[^1];

    /// <summary>Whether a partner motion scans a stunned enemy, and so holds nobody.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for crouching down to it and for the scan.</returns>
    public static bool IsScan(CqcGrab partner) => partner.Motion is ActorMotion.ScanStart or ActorMotion.Scan;

    /// <summary>Whether a partner motion hacks as it plays.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for the two holds that scan and for the scan.</returns>
    public static bool Hacks(CqcGrab partner) =>
        partner.Motion is ActorMotion.CqcScan or ActorMotion.CqcCrouchedScan or ActorMotion.Scan;

    /// <summary>How long a hack from a hold lasts.</summary>
    /// <param name="scanning">The holder's level of Scanning.</param>
    /// <param name="hasScanningEx">Whether the holder has Scanning EX, which nothing jams.</param>
    /// <param name="sopJamming">The victim's level of SOP Jamming.</param>
    /// <returns>The milliseconds, or zero when it does not hack.</returns>
    public static int HoldMilliseconds(int scanning, bool hasScanningEx, int sopJamming) => hasScanningEx
        ? DurationMilliseconds[^1]
        : DurationMilliseconds[Math.Clamp(scanning - sopJamming, 0, DurationMilliseconds.Length - 1)];
}
