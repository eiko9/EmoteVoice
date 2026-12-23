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
