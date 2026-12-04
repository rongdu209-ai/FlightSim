using UnityEngine;

/// <summary>
/// All sound, synthesised at start-up so the project needs no audio files:
/// engine loop, gun, missile launch, explosions, lock tone and missile warning.
/// Lives on the camera (next to the AudioListener); every sound is played in 2D,
/// with volume reduced by hand for distant events.
/// </summary>
public class FlightAudio : MonoBehaviour
{
    public enum Sound { Gun, MissileLaunch, Explosion }

    public AircraftController aircraft;
    public WeaponSystem weapons;
    [Range(0f, 1f)] public float masterVolume = 0.6f;

    const int SampleRate = 44100;
    static FlightAudio instance;

    AudioSource engine, tone, warning, radarWarning, effects;
    AudioClip gunClip, launchClip, explosionClip;
    Damageable playerHealth;

    /// <summary>Plays a one-shot. Sounds far from the camera are quieter; beyond 8 km they are silent.</summary>
    public static void Play(Sound sound, Vector3 position)
    {
        if (instance == null) return;
        float distance = (position - instance.transform.position).magnitude;
        float volume = Mathf.Clamp01(1f - distance / 8000f);
        volume *= volume;
        if (volume <= 0.01f) return;

        AudioClip clip = sound == Sound.Gun ? instance.gunClip
            : sound == Sound.MissileLaunch ? instance.launchClip
            : instance.explosionClip;
        float gain = sound == Sound.Gun ? 0.35f : 1f;
        instance.effects.PlayOneShot(clip, volume * gain * instance.masterVolume);
    }

    void Awake()
    {
        instance = this;

        gunClip = MakeNoiseBurst("Gun", 0.09f, 0.25f, 30f);
        launchClip = MakeNoiseBurst("MissileLaunch", 1.4f, 0.08f, 3f);
        explosionClip = MakeNoiseBurst("Explosion", 1.8f, 0.02f, 3.5f);

        engine = AddSource(MakeEngineLoop(), true);
        tone = AddSource(MakeTone("LockTone", 1100f, 1f, 0f), true);
        warning = AddSource(MakeTone("MissileWarning", 1700f, 0.5f, 8f), true);
        radarWarning = AddSource(MakeTone("RadarWarning", 750f, 0.4f, 3f), true);
        effects = AddSource(null, false);

        engine.volume = 0f;
        engine.Play();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void Update()
    {
        if (aircraft == null) return;
        if (playerHealth == null) playerHealth = aircraft.GetComponent<Damageable>();

        // Engine: pitch and volume follow the engine, with extra roar in afterburner.
        if (aircraft.Crashed)
        {
            engine.volume = 0f;
        }
        else
        {
            engine.pitch = 0.6f + 0.9f * aircraft.EngineLevel;
            engine.volume = (0.12f + 0.3f * aircraft.EngineLevel + (aircraft.Afterburner ? 0.25f : 0f)) * masterVolume;
        }

        SetPlaying(tone, !aircraft.Crashed && weapons != null && weapons.Locked, 0.25f);
        bool inbound = !aircraft.Crashed && MissileInbound(playerHealth);
        SetPlaying(warning, inbound, 0.4f);
        // Slower, lower beep: a SAM radar is tracking us or a fighter is about to launch.
        SetPlaying(radarWarning, !aircraft.Crashed && !inbound &&
            (SamSite.AnyTracking() || AiPilot.AnyLocking(playerHealth)), 0.2f);
    }

    /// <summary>True if any missile in flight is guiding on <paramref name="who"/>.</summary>
    public static bool MissileInbound(Damageable who)
    {
        if (who == null) return false;
        for (int i = 0; i < Missile.Active.Count; i++)
        {
            Missile m = Missile.Active[i];
            if (m != null && m.IsChasing(who)) return true;
        }
        return false;
    }

    void SetPlaying(AudioSource source, bool on, float volume)
    {
        source.volume = volume * masterVolume;
        if (on && !source.isPlaying) source.Play();
        else if (!on && source.isPlaying) source.Stop();
    }

    AudioSource AddSource(AudioClip clip, bool loop)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.playOnAwake = false;
        source.spatialBlend = 0f; // 2D
        return source;
    }

    // ------------------------------------------------------------------ synthesis

    static AudioClip MakeClip(string name, float[] samples)
    {
        AudioClip clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    /// <summary>Low-passed white noise. <paramref name="smoothing"/> near 0 = dull rumble, near 1 = bright hiss.</summary>
    static float[] MakeNoise(int count, float smoothing, int seed)
    {
        System.Random rng = new System.Random(seed);
        float[] samples = new float[count];
        float value = 0f;
        for (int i = 0; i < count; i++)
        {
            float white = (float)rng.NextDouble() * 2f - 1f;
            value += (white - value) * smoothing;
            samples[i] = value;
        }
        return samples;
    }

    static void Normalize(float[] samples, float peak)
    {
        float max = 0.0001f;
        for (int i = 0; i < samples.Length; i++) max = Mathf.Max(max, Mathf.Abs(samples[i]));
        float gain = peak / max;
        for (int i = 0; i < samples.Length; i++) samples[i] *= gain;
    }

    /// <summary>Noise with an exponential decay: gunshots, rocket motors, explosions.</summary>
    static AudioClip MakeNoiseBurst(string name, float seconds, float smoothing, float decay)
    {
        int count = Mathf.RoundToInt(seconds * SampleRate);
        float[] samples = MakeNoise(count, smoothing, name.Length * 7919);
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float attack = Mathf.Clamp01(t / 0.004f);
            samples[i] *= attack * Mathf.Exp(-decay * t);
        }
        Normalize(samples, 0.9f);
        return MakeClip(name, samples);
    }

    /// <summary>Two seconds of jet rumble plus a turbine whine, cross-faded so it loops without a click.</summary>
    static AudioClip MakeEngineLoop()
    {
        int count = SampleRate * 2;
        int fade = SampleRate / 5;
        float[] noise = MakeNoise(count + fade, 0.06f, 4242);
        float[] samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            float n = noise[i];
            if (i < fade)
            {
                // Blend the tail of the noise into the head so the end meets the start.
                float k = i / (float)fade;
                n = noise[i] * k + noise[count + i] * (1f - k);
            }
            // Whole numbers of cycles in two seconds, so the tones loop exactly.
            float t = i / (float)SampleRate;
            float whine = 0.05f * Mathf.Sin(2f * Mathf.PI * 880f * t) + 0.03f * Mathf.Sin(2f * Mathf.PI * 1320f * t);
            samples[i] = n + whine;
        }
        Normalize(samples, 0.9f);
        return MakeClip("Engine", samples);
    }

    /// <summary>One second of sine tone, optionally chopped into beeps (<paramref name="beepsPerSecond"/> > 0).</summary>
    static AudioClip MakeTone(string name, float frequency, float amplitude, float beepsPerSecond)
    {
        int count = SampleRate;
        float[] samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)SampleRate;
            float gate = 1f;
            if (beepsPerSecond > 0f) gate = Mathf.Repeat(t * beepsPerSecond, 1f) < 0.5f ? 1f : 0f;
            samples[i] = amplitude * gate * Mathf.Sin(2f * Mathf.PI * frequency * t);
        }
        return MakeClip(name, samples);
    }
}
