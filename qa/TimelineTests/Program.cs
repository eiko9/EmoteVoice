using System.Buffers.Binary;
using System.Text;
using EmoteVoice;

static void Assert(bool ok, string error)
{
    if (!ok) throw new Exception(error);
}
static int Read32(byte[] b, int p) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p, 4));
static short Read16(byte[] b, int p) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(p, 2));
static void Write32(byte[] b, int p, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p, 4), v);
static void Write16(byte[] b, int p, short v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(p, 2), v);
static void Item(byte[] b, int p, string kind, int size)
{
    Encoding.ASCII.GetBytes(kind).CopyTo(b, p);
    Write32(b, p + 4, size);
}

// Original synthetic one-actor timeline, with an animation event and relative string.
const int root = 28, actor = 44, track = 72, animation = 96, end = 136;
var originalPath = "emote/test_animation";
var timeline = new byte[end + 6 + originalPath.Length + 1];
Item(timeline, 0, "TMLB", timeline.Length);
Write32(timeline, 8, 5);
Item(timeline, 12, "TMDH", 16);
Write16(timeline, 24, 80);
Item(timeline, root, "TMAL", 16);
Write32(timeline, root + 8, end - (root + 8));
Write32(timeline, root + 12, 1);
Item(timeline, actor, "TMAC", 28);
Write16(timeline, actor + 8, 2);
Write32(timeline, actor + 20, end + 2 - (actor + 8));
Write32(timeline, actor + 24, 1);
Item(timeline, track, "TMTR", 24);
Write16(timeline, track + 8, 3);
Write32(timeline, track + 12, end + 4 - (track + 8));
Write32(timeline, track + 16, 1);
Item(timeline, animation, "C010", 40);
Write16(timeline, animation + 8, 4);
Write32(timeline, animation + 12, 80);
Write32(timeline, animation + 32, end + 6 - (animation + 8));
Write16(timeline, end, 2);
Write16(timeline, end + 2, 3);
Write16(timeline, end + 4, 4);
Encoding.ASCII.GetBytes(originalPath).CopyTo(timeline, end + 6);

var before = timeline.ToArray();
var sound = "sound/voice/vo_emote/ev_1234567890.scd";
Assert(TmbSoundInjector.CanInject(timeline), "valid simple timeline rejected");
var patched = TmbSoundInjector.Inject(timeline, sound);
Assert(before.SequenceEqual(timeline), "source changed");
Assert(Read32(patched, 4) == patched.Length && Read32(patched, 8) == 6, "header");
Assert(Encoding.ASCII.GetString(patched, end, 4) == "C063", "sound record missing");
Assert(Read16(patched, end + 8) == 5 && Read16(patched, end + 10) == 0, "event ID/time");
Assert(Read32(patched, end + 12) == 1 && Read32(patched, end + 24) == 0, "duration/sample");
var soundPointer = end + 8 + Read32(patched, end + 20);
Assert(Encoding.ASCII.GetString(patched, soundPointer, sound.Length) == sound, "sound path");
var animationPointer = animation + 8 + Read32(patched, animation + 32);
Assert(Encoding.ASCII.GetString(patched, animationPointer, originalPath.Length) == originalPath, "original path");
Assert(Read16(patched, root + 8 + Read32(patched, root + 8)) == 2, "actor pointer");
Assert(Read16(patched, actor + 8 + Read32(patched, actor + 20)) == 3, "track pointer");
var trackList = track + 8 + Read32(patched, track + 12);
Assert(Read32(patched, track + 16) == 2 && Read16(patched, trackList) == 5 && Read16(patched, trackList + 2) == 4, "track refs");
Assert(TmbSoundInjector.CanInject(patched), "patched timeline doesn't parse");
var unknown = timeline.ToArray();
Encoding.ASCII.GetBytes("C999").CopyTo(unknown, animation);
Assert(!TmbSoundInjector.CanInject(unknown), "accepted unknown record");
var lua = timeline.ToArray();
Write32(lua, track + 20, 1);
Assert(!TmbSoundInjector.CanInject(lua), "accepted conditional track");
var invalidOffset = timeline.ToArray();
Write32(invalidOffset, animation + 32, int.MaxValue);
Assert(!TmbSoundInjector.CanInject(invalidOffset), "accepted broken path offset");
var reusedId = timeline.ToArray();
Write16(reusedId, animation + 8, 3);
Assert(!TmbSoundInjector.CanInject(reusedId), "accepted duplicate ID");
Assert(!TmbSoundInjector.CanInject(timeline[..20]), "accepted truncation");
Console.WriteLine("PASS — compiled TMB injection, original bytes & references preserved, invalid structures rejected");

// A synthetic single-stream header mirrors the required template layout, not game assets.
var template = new byte[480];
Encoding.ASCII.GetBytes("SEDBSSCF").CopyTo(template, 0);
Write32(template, 8, 3);
Write16(template, 12, 0x400);
Write16(template, 14, 0x30);
Write16(template, 0x34, 1);
Write32(template, 0x3c, 0x70);
Write32(template, 0x70, 0x1c0);
Write32(template, 0x1c8, 44100);
Write32(template, 0x1cc, 12);
Write32(template, 0x1d8, 92);
Assert(ScdAudioWriter.IsValidTemplate(template), "valid SCD template rejected");
Assert(!ScdAudioWriter.IsValidTemplate(template[..100]), "truncated template accepted");
var format = new byte[50];
Write16(format, 0, 2);
Write16(format, 2, 1);
Write32(format, 4, 44100);
Write16(format, 12, 256);
Write16(format, 14, 4);
Write16(format, 16, 32);
Write16(format, 18, 500);
Write16(format, 20, 7);
var audio = Enumerable.Range(0, 512).Select(i => (byte)(i * 3 + 17)).ToArray();
// Odd-length metadata with a fake "data" marker tests chunk traversal, not substring search.
var riff = new byte[12 + 8 + 50 + 8 + 6 + 8 + audio.Length];
Encoding.ASCII.GetBytes("RIFF").CopyTo(riff, 0);
Write32(riff, 4, riff.Length - 8);
Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(riff, 8);
Write32(riff, 16, 50);
format.CopyTo(riff, 20);
Encoding.ASCII.GetBytes("JUNK").CopyTo(riff, 70);
Write32(riff, 74, 5);
Encoding.ASCII.GetBytes("dataX").CopyTo(riff, 78);
Encoding.ASCII.GetBytes("data").CopyTo(riff, 84);
Write32(riff, 88, audio.Length);
audio.CopyTo(riff, 92);
using var scd = new MemoryStream();
ScdAudioWriter.Write(scd, template, riff);
var generated = scd.ToArray();
Assert(Read32(generated, 16) == generated.Length, "SCD file size");
Assert(Read32(generated, 448) == audio.Length, "SCD stream size");
Assert(Read32(generated, 452) == 1 && Read32(generated, 456) == 44100, "SCD format");
Assert(generated.AsSpan(480, 50).SequenceEqual(format), "fmt changed");
Assert(generated.AsSpan(572).SequenceEqual(audio), "payload corrupted / truncated");
var wrongRate = riff.ToArray();
Write32(wrongRate, 24, 22050);
try
{
    ScdAudioWriter.Write(Stream.Null, template, wrongRate);
    throw new Exception("incompatible rate accepted");
}
catch (InvalidDataException) { }
try
{
    ScdAudioWriter.Write(Stream.Null, template, riff[..^2]);
    throw new Exception("truncated RIFF accepted");
}
catch (InvalidDataException) { }
Assert(VoiceBankCatalog.Get(4, 1, 2)?.BaseId == 7329000, "Miqo'te female voice 2");
Assert(VoiceBankCatalog.FindByNative(4, 7, 1, 74)?.BaseId == 7329000, "character voice 2");
Assert(VoiceBankCatalog.FindByNative(1, 2, 0, 81)?.Number == 3, "Highlander voice 3");
Assert(VoiceBankCatalog.FindByNative(8, 16, 1, 168)?.Number == 12, "Viera voice 12");
Assert(VoiceBankCatalog.FindByNative(4, 7, 1, 999) == null, "unrecognized native voice");
Assert(VoiceBankCatalog.Get(7, 1, 1)?.Unverified == true, "unknown mapping treated as verified");
var banks = new HashSet<int>();
for (int raceIndex = 0; raceIndex < 9; raceIndex++)
for (int sexIndex = 0; sexIndex < 2; sexIndex++)
for (int voiceNumber = 1; voiceNumber <= 12; voiceNumber++)
{
    var choice = VoiceBankCatalog.Get(raceIndex, sexIndex, voiceNumber)!;
    Assert(banks.Add(choice.BaseId), "duplicate bank");
    Assert(VoiceBankCatalog.FindByBank(choice.BaseId) == choice, "non-reversible bank mapping");
}
Console.WriteLine("PASS — compiled SCD writer, correct metadata and intact ADPCM blocks; 216 unique voice-bank candidates");
