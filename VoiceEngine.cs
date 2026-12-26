using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public enum VoiceRole {
    Organism = 0,
    Terrarium = 1
}

public static class VoiceCatalog {
    public static readonly string[] RuPool = new[] {
        "silero_xenia", "piper_irina", "piper_natasha", "silero_baya", "silero_kseniya",
        "piper_dmitri", "silero_eugene", "piper_ruslan", "piper_denis", "silero_aidar"
    };

    public static readonly string[] EnPool = new[] {
        "piper_en_lessac", "piper_en_amy", "piper_en_kristin", "piper_en_alba", "piper_en_cori",
        "piper_en_ryan", "piper_en_joe", "piper_en_bryce", "piper_en_john", "piper_en_alan"
    };

    public static readonly string[] KoPool = new[] {
        "edge_ko_sunhi", "edge_ko_injoon"
    };

    static readonly object mapGate = new object();
    static readonly Dictionary<string, int> agentSlots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    static int nextFreeSlot = 0;

    static VoiceCatalog() {
        // Pre-seed core agents on distinct slots across both female and male voices
        agentSlots["организм"] = 0;
        agentSlots["organism"] = 0;
        agentSlots["antlune"] = 1;
        agentSlots["edge"] = 2;
        agentSlots["terrarium"] = 5;
        agentSlots["openclaw"] = 6;
    }

    static string SettingsPath { get { return Path.Combine(Bridge.Root, "voice_settings.json"); } }

    public static string GetLanguage() {
        try {
            if (File.Exists(SettingsPath)) {
                var d = Bridge.Json().Deserialize<Dict>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                string lang = Bridge.Str(d, "language").ToLowerInvariant();
                if (lang == "ru" || lang == "en" || lang == "ko") return lang;
            }
        } catch { }
        return "ru";
    }

    public static void SetLanguage(string lang) {
        if (lang != "ru" && lang != "en" && lang != "ko") lang = "ru";
        try {
            var d = new Dict();
            d["language"] = lang;
            File.WriteAllText(SettingsPath, Bridge.Json().Serialize(d), new UTF8Encoding(false));
        } catch { }
    }

    public static string[] GetActivePool(string langOverride) {
        string lang = String.IsNullOrEmpty(langOverride) ? GetLanguage() : langOverride.ToLowerInvariant();
        if (lang == "en") return EnPool;
        if (lang == "ko") return KoPool;
        return RuPool;
    }

    static string NormalizeAgentKey(string agentName) {
        if (String.IsNullOrWhiteSpace(agentName)) return "antlune";
        string s = agentName.Trim();
        int paren = s.IndexOf('(');
        if (paren > 0) s = s.Substring(0, paren).Trim();
        int space = s.IndexOf(' ');
        if (space > 0) s = s.Substring(0, space).Trim();
        return s.ToLowerInvariant();
    }

    public static string GetVoiceForAgent(string agentName, string langOverride) {
        string[] pool = GetActivePool(langOverride);
        string key = NormalizeAgentKey(agentName);
        int slot;
        lock (mapGate) {
            if (!agentSlots.TryGetValue(key, out slot)) {
                // Find the next unused slot in [0..pool.Length-1] before wrapping
                var used = new HashSet<int>(agentSlots.Values);
                int chosen = -1;
                for (int i = 0; i < pool.Length; i++) {
                    int candidate = (nextFreeSlot + i) % pool.Length;
                    if (!used.Contains(candidate)) { chosen = candidate; break; }
                }
                if (chosen < 0) chosen = nextFreeSlot % pool.Length;
                slot = chosen;
                agentSlots[key] = slot;
                nextFreeSlot = (chosen + 1) % Math.Max(1, pool.Length);
            }
        }
        return pool[slot % pool.Length];
    }

    public static string GetVoiceForAgent(string agentName) {
        return GetVoiceForAgent(agentName, null);
    }

    public static string LanguageDisplayLabel(string lang) {
        if (lang == "en") return "EN";
        if (lang == "ko") return "KO";
        return "RU";
    }
}

public sealed class VoiceEngine {
    readonly VoiceRole role;
    readonly object gate = new object();
    SoundPlayer activeWavPlayer;
    MediaPlayer activeMediaPlayer;
    Process activeSynthProc;
    System.Speech.Synthesis.SpeechSynthesizer sapiFallback;
    volatile bool speaking;
    int serial;

    public event Action<bool> SpeakingChanged;
    public bool IsSpeaking { get { return speaking; } }
    public string VoiceDisplayName {
        get { return VoiceCatalog.LanguageDisplayLabel(VoiceCatalog.GetLanguage()); }
    }

    public VoiceEngine(VoiceRole role) {
        this.role = role;
    }

    int CurrentSerial() {
        return Interlocked.CompareExchange(ref serial, 0, 0);
    }

    void Notify(bool state) {
        speaking = state;
        var handler = SpeakingChanged;
        if (handler != null) handler(state);
    }

    public void Stop() {
        Interlocked.Increment(ref serial);
        StopCurrentOnly();
        Notify(false);
    }

    void StopCurrentOnly() {
        lock (gate) {
            if (activeSynthProc != null) {
                try { if (!activeSynthProc.HasExited) activeSynthProc.Kill(); } catch { }
                try { activeSynthProc.Dispose(); } catch { }
                activeSynthProc = null;
            }
            if (activeWavPlayer != null) {
                try { activeWavPlayer.Stop(); } catch { }
                try { activeWavPlayer.Dispose(); } catch { }
                activeWavPlayer = null;
            }
            if (activeMediaPlayer != null) {
                var mp = activeMediaPlayer;
                activeMediaPlayer = null;
                try {
                    if (Application.Current != null) {
                        Application.Current.Dispatcher.BeginInvoke(new Action(() => {
                            try { mp.Stop(); mp.Close(); } catch { }
                        }));
                    }
                } catch { }
            }
            if (sapiFallback != null) {
                try { sapiFallback.SpeakAsyncCancelAll(); } catch { }
            }
        }
    }

    public void SpeakAsync(string text) {
        string defaultAgent = role == VoiceRole.Organism ? "Организм" : "Terrarium";
        SpeakAsAgentAsync(defaultAgent, text);
    }

    public void SpeakAsAgentAsync(string agentName, string text) {
        string vid = VoiceCatalog.GetVoiceForAgent(agentName);
        SpeakWithVoiceAsync(vid, text);
    }

    public void SpeakWithVoiceAsync(string voiceId, string text) {
        if (String.IsNullOrWhiteSpace(text)) return;
        string clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (clean.Length > 850) clean = clean.Substring(0, 850);
        int myId = Interlocked.Increment(ref serial);
        StopCurrentOnly();
        Notify(true);

        Task.Run(() => {
            try {
                if (TrySpeakNeural(voiceId, clean, myId)) return;
                TrySpeakSapiFallback(clean, myId);
            } catch {
                if (CurrentSerial() == myId) Notify(false);
            }
        });
    }

    bool TrySpeakNeural(string voiceId, string text, int myId) {
        string script = Path.Combine(Bridge.Root, "tts_speak.py");
        if (!File.Exists(script)) return false;

        string idTag = Guid.NewGuid().ToString("N").Substring(0, 10);
        string tmpDir = Path.Combine(Path.GetTempPath(), "antlune_tts");
        Directory.CreateDirectory(tmpDir);
        string txtFile = Path.Combine(tmpDir, "t_" + idTag + ".txt");
        string outBase = Path.Combine(tmpDir, "a_" + idTag);
        string roleName = role == VoiceRole.Organism ? "organism" : "terrarium";
        string audioPath = "";

        try {
            File.WriteAllText(txtFile, text, new UTF8Encoding(false));
            string py = File.Exists(Bridge.Python) ? Bridge.Python : "python.exe";
            string args = "-B -X utf8 \"" + script + "\" --role " + roleName + " --voice " + voiceId + " --text-file \"" + txtFile + "\" --out-base \"" + outBase + "\"";
            var psi = new ProcessStartInfo(py, args) {
                WorkingDirectory = Bridge.Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            string stdout = "";
            using (var proc = new Process { StartInfo = psi }) {
                lock (gate) {
                    if (CurrentSerial() != myId) return true;
                    activeSynthProc = proc;
                }
                proc.Start();
                stdout = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(25000);
                lock (gate) {
                    if (activeSynthProc == proc) activeSynthProc = null;
                }
                if (CurrentSerial() != myId) return true;
                if (proc.ExitCode != 0) return false;
            }

            foreach (string line in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
                if (line.StartsWith("OK:")) {
                    int idx = line.IndexOf(':', 3);
                    if (idx > 0) audioPath = line.Substring(idx + 1).Trim();
                }
            }
            if (String.IsNullOrEmpty(audioPath) || !File.Exists(audioPath)) return false;

            if (audioPath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) {
                byte[] wavBytes = File.ReadAllBytes(audioPath);
                var ms = new MemoryStream(wavBytes);
                var player = new SoundPlayer(ms);
                lock (gate) {
                    if (CurrentSerial() != myId) { player.Dispose(); ms.Dispose(); return true; }
                    activeWavPlayer = player;
                }
                try {
                    player.PlaySync();
                } finally {
                    lock (gate) { if (activeWavPlayer == player) activeWavPlayer = null; }
                    try { player.Dispose(); } catch { }
                    try { ms.Dispose(); } catch { }
                    if (CurrentSerial() == myId) Notify(false);
                }
                return true;
            } else {
                var done = new ManualResetEventSlim(false);
                if (Application.Current == null) return false;
                Application.Current.Dispatcher.Invoke(() => {
                    if (CurrentSerial() != myId) { done.Set(); return; }
                    var mp = new MediaPlayer();
                    mp.MediaEnded += (s, e) => { try { mp.Close(); } catch { } done.Set(); };
                    mp.MediaFailed += (s, e) => { try { mp.Close(); } catch { } done.Set(); };
                    lock (gate) { activeMediaPlayer = mp; }
                    mp.Open(new Uri(audioPath, UriKind.Absolute));
                    mp.Play();
                });
                done.Wait(60000);
                lock (gate) { activeMediaPlayer = null; }
                if (CurrentSerial() == myId) Notify(false);
                return true;
            }
        } catch {
            return false;
        } finally {
            try { if (File.Exists(txtFile)) File.Delete(txtFile); } catch { }
            try { if (!String.IsNullOrEmpty(audioPath) && File.Exists(audioPath)) File.Delete(audioPath); } catch { }
            try { if (File.Exists(outBase + ".mp3")) File.Delete(outBase + ".mp3"); } catch { }
            try { if (File.Exists(outBase + ".wav")) File.Delete(outBase + ".wav"); } catch { }
        }
    }

    void TrySpeakSapiFallback(string text, int myId) {
        try {
            var synth = new System.Speech.Synthesis.SpeechSynthesizer();
            synth.SetOutputToDefaultAudioDevice();
            synth.Rate = 0;
            foreach (System.Speech.Synthesis.InstalledVoice v in synth.GetInstalledVoices()) {
                if (v.Enabled && v.VoiceInfo.Culture.Name.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) {
                    synth.SelectVoice(v.VoiceInfo.Name);
                    break;
                }
            }
            lock (gate) { sapiFallback = synth; }
            if (CurrentSerial() == myId) synth.Speak(text);
        } catch {
        } finally {
            if (CurrentSerial() == myId) Notify(false);
        }
    }
}
}
