using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Tests;

/// <summary>
/// The frame counter in the peer-to-peer header: sixteen bits, with compression a
/// toggle of bit 15 read against the counter the receiver expects.
/// </summary>
/// <remarks>
/// These pin arithmetic that a single round cannot exercise: a round's counter stops
/// at 18665, so the crossing of <c>0x8000</c> only happens in a longer session — the
/// 2026-11-30 run crossed it at frame 32 768 and the console dropped everything after
/// it. The rules are <c>build_p2p_frame</c> (<c>0x264c78</c>) and
/// <c>decode_p2p_datagram</c> (<c>0x2666c8</c>); see <see cref="FrameCounterUtility"/>.
/// </remarks>
[Trait("Category", "Shared")]
public sealed class FrameCounterUtilityTests
{
    [Fact]
    public void ValueUndoesTheCompressionToggleAgainstTheExpectedCounter()
    {
        // A compressed frame from the capture: header 0x8005 is counter 5.
        Assert.Equal(5, FrameCounterUtility.Value(0x8005, 5));
        Assert.True(FrameCounterUtility.IsCompressed(0x8005, 5));
        Assert.Equal(4, FrameCounterUtility.Value(0x0004, 4));
        Assert.False(FrameCounterUtility.IsCompressed(0x0004, 4));

        // Past 0x8000 the same bit is the counter's own: a plain frame is not compressed,
        // and a compressed one has the bit cleared.
        Assert.False(FrameCounterUtility.IsCompressed(0x8000, 0x8000));
        Assert.Equal(0x8000, FrameCounterUtility.Value(0x8000, 0x8000));
        Assert.True(FrameCounterUtility.IsCompressed(0x0001, 0x8001));
        Assert.Equal(0x8001, FrameCounterUtility.Value(0x0001, 0x8001));
    }

    [Fact]
    public void IsCompressedUsesTheImagesBoundary()
    {
        // `((short)delta - 0x4000) & 0x8000 == 0`: 0x4000 ahead is toggled, 0x4000 behind is not.
        Assert.False(FrameCounterUtility.IsCompressed(0x3fff, 0));
        Assert.True(FrameCounterUtility.IsCompressed(0x4000, 0));
        Assert.False(FrameCounterUtility.IsCompressed(0xc000, 0));
        Assert.True(FrameCounterUtility.IsCompressed(0xbfff, 0));
    }

    [Fact]
    public void ACounterRoundTripsThroughItsHeaderAcrossTheWholeRange()
    {
        for (var counter = 0; counter <= 0xffff; counter++)
        {
            var value = (ushort)counter;
            Assert.Equal(value, FrameCounterUtility.Value(FrameCounterUtility.Header(value, false), value));
            Assert.Equal(value, FrameCounterUtility.Value(FrameCounterUtility.Header(value, true), value));
        }
    }

    [Fact]
    public void NextRunsThroughSixteenBits()
    {
        // Wrapping at 0x7fff wrote 0 where the peer expected 0x8000, which it reads as
        // a compressed frame and drops.
        Assert.Equal(0x8000, FrameCounterUtility.Next(0x7fff));
        Assert.Equal(0x0000, FrameCounterUtility.Next(0xffff));
    }

    [Fact]
    public void IsNewerFollowsTheCounterForwardsAcrossTheWrap()
    {
        Assert.True(FrameCounterUtility.IsNewer(2, 1));
        Assert.True(FrameCounterUtility.IsNewer(0x8000, 0x7fff));
        Assert.True(FrameCounterUtility.IsNewer(0x0000, 0xffff));
        Assert.True(FrameCounterUtility.IsNewer(0x0100, 0xffff));
    }

    [Fact]
    public void IsNewerRejectsARepeatAndAnOlderSequence()
    {
        Assert.False(FrameCounterUtility.IsNewer(1, 1));
        Assert.False(FrameCounterUtility.IsNewer(1, 2));
        Assert.False(FrameCounterUtility.IsNewer(0xfffe, 0x0001));
        Assert.False(FrameCounterUtility.IsNewer(0x8000, 0x0000));
    }

    [Fact]
    public void AnAcknowledgementTypeCannotCarryMoreThanTwelveBits()
    {
        // What the server used to build: the reliable class ORed with a
        // fifteen-bit sequence. Above 4095 the sequence's own high bits collide
        // with the class, and the acknowledgement stops being an
        // acknowledgement -- 16384 comes out as 0x5000, the keep-alive, and
        // 16385 as 0x5001, the roster head.
        const ushort reliableClass = UdpCommandConstants.AcknowledgementClass;
        var unmasked = (ushort)(reliableClass | 0x4001);
        Assert.Equal(UdpCommandConstants.RosterHead, unmasked);
        Assert.Equal(UdpCommandConstants.KeepAlive, (ushort)(reliableClass | 0x4000));

        // Masked to what the type can carry, it stays inside the ack range.
        var masked = (ushort)(reliableClass |
            (0x4001 & UdpCommandConstants.AcknowledgementIdentifierMask));
        Assert.Equal(0x1001, masked);
        Assert.Equal(
            UdpCommandConstants.AcknowledgementClass,
            masked & 0xf000);
    }

    [Fact]
    public void ASequenceAndItsWrappedCounterNameTheSameAcknowledgement()
    {
        // The capture's only acknowledgements all read 0x1001, which names
        // sequences 1, 4097, 8193, 12289 and 16385 alike.
        var names = new HashSet<ushort>();
        for (var sequence = 1; sequence <= 18665; sequence += 4096)
        {
            names.Add((ushort)(UdpCommandConstants.AcknowledgementClass |
                (sequence & UdpCommandConstants.AcknowledgementIdentifierMask)));
        }

        Assert.Equal(0x1001, Assert.Single(names));
    }
}