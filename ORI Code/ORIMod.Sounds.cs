using Brutal.ImGuiApi;
using KSA;

namespace PentARA;

// The exposure sounds (PentARASounds.xml): one chime for a warning, and a beep that goes on for as long as a kitten is critical
public partial class Mod
{
    private static bool ExposureSound = true;   // the chime
    private static bool CriticalSound = true;   // the beeping
    private static double SoundVolume = 100;     // for both, in per cent on top of the game's interface volume. 0 = off
    private static bool _soundFailed;

    private const long ChimeGapMs = 10000;   // kittens in the same cloud are warned one after another; a chime for each would be a nuisance
    private const long BeepMs = 1000;        // how long PentARA_Critical.wav is, so that the next one follows on without a gap
    private long _lastChime = -ChimeGapMs;
    private long _nextBeep;
    private bool _beeping;

    private void PlayChime()
    {
        var now = Environment.TickCount64;
        if (!ExposureSound || SoundVolume <= 0 || _beeping || now - _lastChime < ChimeGapMs) return;
        _lastChime = now;
        Play("PentARA_Warning");
    }

    // Every frame. Not for a kitten at 100%: it is dead, or cannot die with those turned off, and would beep without end.
    private void AlarmUpdate()
    {
        var critical = false;
        if (CriticalSound && SoundVolume > 0 && _exposure.Count > 0 && Universe.CurrentSystem != null && IsPaused() != true)
            foreach (var kv in _exposure) critical |= LevelOf(kv.Value) == ExposureLevel.Critical;
        if (critical != _beeping) Log(critical ? "alarm on" : "alarm off");
        _beeping = critical;
        if (!critical) return;
        var now = Environment.TickCount64;
        if (now < _nextBeep) return;
        _nextBeep = now - _nextBeep > 200 ? now + BeepMs : _nextBeep + BeepMs;   // from when it was due, so the rhythm does not drift
        Play("PentARA_Critical");
    }

    // Squared, so that half way along the slider also sounds about half as loud
    private static float Loudness => (float)Math.Pow(Math.Clamp(SoundVolume, 0, 100) / 100, 2);

    private static void Play(string id)
    {
        if (_soundFailed) return;
        try
        {
            if (!ModLibrary.TryGet<SoundBehavior>(id, out var sound) || sound == null) { _soundFailed = true; Log($"sound {id} was not found"); return; }
            GameAudio.Play2DSound(sound, out _, Loudness, false);
            if (id == "PentARA_Warning") Log("chime");
        }
        catch (Exception e) { _soundFailed = true; Log($"sound error, sounds are off: {Inner(e).Message}"); }
    }
}
