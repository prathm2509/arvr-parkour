using UnityEngine;

// Row to the beat: a metronome click at a stroke rate that rises through the course
// (section 1 warm-up, section 2 climb, section 3 sprint). A pull that STARTS within `window` seconds
// of a click counts as on the beat: StoneRow gives it extra push and this plays a chime.
// The sounds are generated in code, so no audio files are needed.
// LocomotionTechnique adds this component automatically.
public class StrokeBeat : MonoBehaviour
{
    [Tooltip("Off since the 9 Dec test: the user found the clicks annoying. Turn on to bring the beat back.")]
    public bool beatOn = false;
    [Tooltip("Strokes per minute in sections 1, 2 and 3.")]
    public float[] spmBySection = { 24f, 28f, 32f };
    [Tooltip("Seconds either side of a click that still count as on the beat.")]
    public float window = 0.3f;
    [Range(0f, 1f)] public float volume = 0.6f;

    [Header("Debug (read only)")]
    [SerializeField] int section;   // 0 = not running
    [SerializeField] float spm;

    public float Spm => section > 0 ? spm : 0f;
    public bool Running => beatOn && section > 0;

    AudioSource source;
    AudioClip click, accent, chime;
    float period, lastBeat = -100f, nextBeat;
    int beatCount;

    public void Init(Transform head)
    {
        var go = new GameObject("StrokeBeat");
        go.transform.SetParent(head, false);
        source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f; // plain stereo, not placed in the world
        click = Tone("click", 1000f, 0f, 0.05f);
        accent = Tone("accent", 1300f, 0f, 0.06f);
        chime = Tone("chime", 1568f, 2093f, 0.14f);
    }

    // section 1..3 starts the click at that section's rate; 0 stops it.
    public void SetSection(int s)
    {
        section = s;
        if (s <= 0 || spmBySection.Length == 0) return;
        spm = spmBySection[Mathf.Clamp(s - 1, 0, spmBySection.Length - 1)];
        period = 60f / Mathf.Max(1f, spm);
        nextBeat = Time.time + 0.5f;
        beatCount = 0;
    }

    public bool IsOnBeat(float t)
    {
        if (!Running) return false;
        return Mathf.Min(Mathf.Abs(t - lastBeat), Mathf.Abs(nextBeat - t)) <= window;
    }

    public void PlayChime()
    {
        if (Running && source != null) source.PlayOneShot(chime, volume);
    }

    void Update()
    {
        if (!Running || source == null) return;
        if (Time.time >= nextBeat)
        {
            lastBeat = nextBeat;
            nextBeat += period;
            if (nextBeat < Time.time) nextBeat = Time.time + period; // after a hitch, don't fire a burst
            source.PlayOneShot(beatCount % 4 == 0 ? accent : click, volume);
            beatCount++;
        }
    }

    // A short sine tone (optionally sliding to a second pitch) with a quick fade-out.
    static AudioClip Tone(string name, float hz, float hz2, float seconds)
    {
        const int rate = 44100;
        int n = Mathf.CeilToInt(rate * seconds);
        var data = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            float f = hz2 > 0f ? Mathf.Lerp(hz, hz2, t) : hz;
            phase += 2f * Mathf.PI * f / rate;
            float env = Mathf.Min(1f, i / (rate * 0.003f)) * Mathf.Pow(1f - t, 3f); // 3 ms attack, fast decay
            data[i] = Mathf.Sin(phase) * env * 0.8f;
        }
        var clip = AudioClip.Create(name, n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
