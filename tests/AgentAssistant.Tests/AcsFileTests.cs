// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AgentAssistant.Tests;

public class AcsFileTests
{
    private static readonly AcsFile Acs = AcsFile.Parse(AcsSynth.Build());

    [Fact]
    public void ReadsCharacterInfo()
    {
        Assert.Equal("TestBlob", Acs.Name);
        Assert.Equal(AcsSynth.W, Acs.Width);
        Assert.Equal(AcsSynth.H, Acs.Height);
        Assert.Equal(4, Acs.Images.Count);
        Assert.All(Acs.Images, Assert.NotNull);
    }

    [Fact]
    public void RejectsOtherFiles()
    {
        var ex = Assert.Throws<InvalidDataException>(() => AcsFile.Parse(new byte[64]));
        Assert.False(string.IsNullOrEmpty(ex.Message));
    }

    [Fact]
    public void DecompressRoundTripsTheEncoder()
    {
        var (flat, stride) = AcsSynth.BodyImage(eyeDy: -6);
        var packed = AcsSynth.Compress(flat, stride, AcsSynth.H);
        Assert.Equal(flat, AcsFile.Decompress(packed, flat.Length));
    }

    [Theory]
    [InlineData(0)] // compressed
    [InlineData(2)] // uncompressed
    public void DecodesImagesTopDownWithTransparency(int index)
    {
        var img = Acs.Images[index]!;
        var (flat, stride) = AcsSynth.BodyImage(0, index == 2 ? (byte)7 : (byte)6);
        for (int y = 0; y < img.Height; y++)
        for (int x = 0; x < img.Width; x++)
        {
            // The file stores rows bottom-up; the decoded image is top-down.
            byte i = flat[(img.Height - 1 - y) * stride + x];
            int p = (y * img.Width + x) * 4;
            if (i == 0)
            {
                Assert.Equal(0, img.Bgra[p + 3]);
                continue;
            }
            var (r, g, b) = AcsSynth.Palette[i];
            Assert.Equal(new[] { b, g, r, (byte)255 }, img.Bgra[p..(p + 4)]);
        }
    }

    [Fact]
    public void ReadsAnimationsBranchesAndReturn()
    {
        Assert.Equal(5, Acs.Animations.Count);
        var idle = Acs.Animations["idle1_1"]; // case-insensitive
        Assert.Equal(1, idle.TransitionType);
        Assert.Equal(3, idle.Frames[0].ExitFrame);
        var branch = Assert.Single(idle.Frames[2].Branches);
        Assert.Equal((1, 30), (branch.FrameIndex, branch.Probability));

        var congratulate = Acs.Animations["Congratulate"];
        Assert.Equal(0, congratulate.TransitionType);
        Assert.Equal("RestPose", congratulate.ReturnAnimation);
        Assert.Equal(400, congratulate.Frames[0].DurationMs); // stored in 1/100 s
    }

    [Fact]
    public void NormalizesStateNames()
    {
        Assert.Equal(new[] { "Idle1_1" }, Acs.States["idlinglevel1"]);
        Assert.Equal(new[] { "Show" }, Acs.States["showing"]);
        Assert.Equal("idlinglevel1", AcsFile.NormalizeState("Idling Level 1"));
    }

    [Fact]
    public void ExtractsSoundsAsWav()
    {
        var wav = Assert.Single(Acs.Sounds);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(0, Acs.Animations["Show"].Frames[0].SoundIndex);
    }

    [Fact]
    public void CompositesLaterImagesOnTop()
    {
        // GetAttention frame 1 = [badge at (4,4), body at (0,0)]; they overlap at (13,12).
        var frame = Acs.Animations["GetAttention"].Frames[1];
        byte[] Pixel(byte[] buf, int x, int y) => buf[((y * AcsSynth.W + x) * 4)..((y * AcsSynth.W + x) * 4 + 4)];

        var normal = Acs.Composite(frame);
        var (r, g, b) = AcsSynth.Palette[2]; // body fill
        Assert.Equal(new[] { b, g, r, (byte)255 }, Pixel(normal, 13, 12));

        var reversed = Acs.Composite(frame, reverseLayers: true);
        (r, g, b) = AcsSynth.Palette[5]; // badge
        Assert.Equal(new[] { b, g, r, (byte)255 }, Pixel(reversed, 13, 12));

        // Outside every image stays transparent.
        Assert.Equal(0, Pixel(normal, 0, 0)[3]);
    }

    [Fact]
    public void PlayableLengthIgnoresTrailingEmptyFrames()
    {
        foreach (var anim in Acs.Animations.Values)
            Assert.InRange(anim.PlayableLength, 1, anim.Frames.Count);
    }
}
