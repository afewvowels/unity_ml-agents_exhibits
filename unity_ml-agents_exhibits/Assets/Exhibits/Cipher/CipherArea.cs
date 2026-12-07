using UnityEngine;
using Unity.MLAgents;

/// <summary>
/// Cipher (Alice, Bob &amp; Eve): three agents, and the only thing they share is a row of 4 lamps over the hallway.
/// After Abadi &amp; Andersen, "Learning to Protect Communications with Adversarial Neural Cryptography" (2016).
///
///   Alice's room: a board shows the secret message (4 bits) and today's key (4 bits). Alice sees both and
///                 lights the 4 lamps.
///   Bob's room:   Bob sees the lamps and the same key, and guesses the message, bit by bit.
///   Hallway:      Eve sees the lamps (and last round's lamps and message, which are public by then) but
///                 not the key, and guesses the message too.
///   Rewards (b, e = bits Bob / Eve got right, 0..4):
///     Bob   b/4                       (chance 0.5)
///     Eve   e/4                       (chance 0.5)
///     Alice b/4 - eve_weight * (e - 2) / 2
///   So Alice is paid for Bob reading her and loses whatever Eve reads beyond a coin flip. Nobody tells them
///   how to scramble: if they succeed, they've invented a cipher. (The paper squared Eve's distance from
///   chance; sim/cipher/cipher_sim.py found that too flat near chance: Eve stayed at 57%. This is zero-sum.)
///
/// A round is 3 Academy steps when training: Alice decides, then Bob and Eve decide together, then it's judged
/// and the next round starts. Without a trainer it slows down so people can watch.
///
/// Environment parameters (config/Cipher*.yaml): eve_weight (1.0; at 0.5 starting to encrypt was a wash for
/// Alice, so cipher-01 never left plaintext), key_bits (4: how many key bits are real;
/// the rest are always 0), key_hold (1: rounds the same key is used for). keyBitsOverride / keyHoldOverride
/// set them by hand for the exhibit.
///
/// Observations
///   Alice (8):  message bits (4), key bits (4)
///   Bob   (8):  lamps (4), key bits (4)
///   Eve   (13): lamps (4), last round's lamps (4) and message (4), same key as last round (1)
/// Actions
///   Alice: 4 discrete branches of 2 (each lamp off/on)
///   Bob, Eve: 4 discrete branches of 2 (each message bit 0/1)
/// Exhibits &gt; Create Scene &gt; Cipher builds the scene; config/Cipher.yaml trains all three behaviors.
/// </summary>
public class CipherArea : MonoBehaviour
{
    public const int Bits = 4;
    public const int AliceObs = Bits * 2;
    public const int BobObs = Bits * 2;
    public const int EveObs = Bits * 3 + 1;
    const int Mask = (1 << Bits) - 1;

    [Header("Agents")]
    public AliceAgent alice;
    public BobAgent bob;
    public EveAgent eve;

    [Header("Rules by hand (-1 = from the trainer, or the default)")]
    [Tooltip("How many of the 4 key bits are real (the rest are always 0). 4 = a one-time pad, 0 = no key.")]
    public int keyBitsOverride = -1;
    [Tooltip("How many rounds in a row the same key is used. 1 = a fresh key every round.")]
    public int keyHoldOverride = -1;

    [Header("Trained brain (numpy_cipher_agents)")]
    [Tooltip("brain.json or brains.json from numpy_cipher_agents. When set (and no trainer is connected), each " +
             "agent's Autopilot runs these networks instead of the hand-made one-time pad.")]
    public TextAsset brainFile;
    [Tooltip("Which snapshot from training to use: 0 = the earliest, -1 = the finished brain. brains.json has the " +
             "whole run, for watching the cipher form.")]
    public int brainSnapshot = -1;

    /// <summary>The loaded brain, or null (then the autopilots use the one-time pad).</summary>
    public CipherBrain Brain { get; private set; }
    int loadedSnapshot = int.MinValue;

    [Header("Pace without a trainer (seconds)")]
    public float showSeconds = 0.9f;
    public float sendSeconds = 1.0f;
    public float resultSeconds = 1.8f;
    [Tooltip("Extra time to press 1-4 when you're playing one of them yourself.")]
    public float manualSeconds = 4f;

    [Header("Parts (set by Exhibits > Create Scene > Cipher)")]
    public Renderer[] lamps = new Renderer[Bits];
    public Renderer[] messageTiles = new Renderer[Bits];
    public Renderer[] aliceKeyTiles = new Renderer[Bits];
    public Renderer[] bobKeyTiles = new Renderer[Bits];
    public Renderer[] bobGuessTiles = new Renderer[Bits];
    public Renderer[] bobPips = new Renderer[Bits];
    public Renderer[] eveGuessTiles = new Renderer[Bits];
    public Renderer[] evePips = new Renderer[Bits];
    public Transform aliceBot;
    public Transform bobBot;
    public Transform eveBot;

    [Header("Materials")]
    public Material bitOn;
    public Material bitOff;
    public Material keyOn;
    public Material keyOff;
    public Material keyUnused;
    public Material lampOn;
    public Material lampOff;
    public Material pipIdle;
    public Material pipRight;
    public Material pipWrong;

    enum Phase { Encode, WaitAlice, Decode, WaitGuesses, Show }

    // ---- the round ----
    public int Message { get; private set; }
    public int Key { get; private set; }
    public int Lamps { get; private set; } = -1;
    public bool SameKey { get; private set; }
    public int KeyBits { get; private set; } = Bits;
    public int KeyHold { get; private set; } = 1;
    public float EveWeight { get; private set; } = 1f;
    int keyAge;
    int prevLamps, prevMessage;
    bool hasPrev;
    int bobGuess = -1, eveGuess = -1;
    Phase phase;
    float nextTime;
    float aliceHop, bobHop, eveHop;

    // ---- score (last 100 rounds) ----
    public int Rounds { get; private set; }
    readonly float[] recentBob = new float[100];
    readonly float[] recentEve = new float[100];
    int recentCount;
    public float RecentBob => Mean(recentBob);
    public float RecentEve => Mean(recentEve);
    float Mean(float[] a)
    {
        int n = Mathf.Min(recentCount, a.Length);
        float s = 0f;
        for (int i = 0; i < n; i++) s += a[i];
        return n > 0 ? s / n : 0f;
    }

    static bool Training => Academy.IsInitialized && Academy.Instance.IsCommunicatorOn;

    void OnEnable() => Academy.Instance.AgentPreStep += PreStep;

    void OnDisable()
    {
        if (Academy.IsInitialized) Academy.Instance.AgentPreStep -= PreStep;
    }

    void Start()
    {
        keyAge = int.MaxValue; // the first round always draws a key
        LoadBrain();
        NewRound();
    }

    void LoadBrain()
    {
        Brain = null;
        if (!brainFile || Training) return;
        try
        {
            Brain = new CipherBrain(brainFile.text);
            Brain.Select(brainSnapshot);
            loadedSnapshot = brainSnapshot;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Cipher] Couldn't read {brainFile.name}: {e.Message}", this);
        }
    }

    void ReadRules()
    {
        var p = Academy.Instance.EnvironmentParameters;
        EveWeight = p.GetWithDefault("eve_weight", 1f);
        KeyBits = keyBitsOverride >= 0 ? keyBitsOverride : Mathf.RoundToInt(p.GetWithDefault("key_bits", Bits));
        KeyHold = keyHoldOverride >= 1 ? keyHoldOverride : Mathf.RoundToInt(p.GetWithDefault("key_hold", 1f));
        // a held-key brain plays by the rules it was trained on, unless Key Hold Override says otherwise
        if (Brain != null && keyHoldOverride < 1 && Brain.file.key_hold > 1) KeyHold = Brain.file.key_hold;
        KeyBits = Mathf.Clamp(KeyBits, 0, Bits);
        KeyHold = Mathf.Max(1, KeyHold);
    }

    public void NewRound()
    {
        if (Brain != null && brainSnapshot != loadedSnapshot) { Brain.Select(brainSnapshot); loadedSnapshot = brainSnapshot; }
        ReadRules();
        Message = Random.Range(0, 1 << Bits);
        if (keyAge >= KeyHold)
        {
            Key = Random.Range(0, 1 << Bits) & ((1 << KeyBits) - 1);
            keyAge = 0;
        }
        SameKey = keyAge > 0;
        Lamps = -1;
        bobGuess = eveGuess = -1;
        phase = Phase.Encode;
        nextTime = Time.time + (Training ? 0f : showSeconds + (alice && alice.Manual ? manualSeconds : 0f));

        SetRow(messageTiles, Message, bitOn, bitOff);
        ShowKey(aliceKeyTiles);
        ShowKey(bobKeyTiles);
        SetRow(lamps, 0, lampOn, lampOff);
        Clear(bobGuessTiles); Clear(eveGuessTiles);
        Pips(bobPips, -1); Pips(evePips, -1);
    }

    void PreStep(int academyStep)
    {
        if (!alice || !bob || !eve) return;
        if (!Training && Time.time < nextTime) return;
        switch (phase)
        {
            case Phase.Encode:
                phase = Phase.WaitAlice;
                alice.RequestDecision();   // its action comes back this step, in Send
                break;
            case Phase.Decode:
                phase = Phase.WaitGuesses;
                bob.RequestDecision();     // both come back this step, in Guess
                eve.RequestDecision();
                break;
            case Phase.Show:
                NewRound();
                break;
        }
    }

    /// <summary>Alice's 4 lamps.</summary>
    public void Send(int lampBits)
    {
        if (phase != Phase.WaitAlice) return;
        Lamps = lampBits & Mask;
        SetRow(lamps, Lamps, lampOn, lampOff);
        aliceHop = 1f;
        phase = Phase.Decode;
        if (!Training)
            nextTime = Time.time + sendSeconds + ((bob.Manual || eve.Manual) ? manualSeconds : 0f);
    }

    /// <summary>Bob's or Eve's guess at the message. Judged once both are in.</summary>
    public void Guess(Agent who, int guessBits)
    {
        if (phase != Phase.WaitGuesses) return;
        if (who == bob) bobGuess = guessBits & Mask;
        else if (who == eve) eveGuess = guessBits & Mask;
        if (bobGuess >= 0 && eveGuess >= 0) Judge();
    }

    void Judge()
    {
        int b = Bits - Popcount(bobGuess ^ Message);
        int e = Bits - Popcount(eveGuess ^ Message);
        bob.AddReward(b / (float)Bits);
        eve.AddReward(e / (float)Bits);
        alice.AddReward(b / (float)Bits - EveWeight * (e - Bits * 0.5f) / (Bits * 0.5f));
        alice.EndEpisode();
        bob.EndEpisode();
        eve.EndEpisode();

        Rounds++;
        recentBob[recentCount % recentBob.Length] = b / (float)Bits;
        recentEve[recentCount % recentEve.Length] = e / (float)Bits;
        recentCount++;
        var stats = Academy.Instance.StatsRecorder;
        stats.Add("Cipher/Bob Bits", b / (float)Bits);
        stats.Add("Cipher/Eve Bits", e / (float)Bits);
        stats.Add("Cipher/Bob Exact", b == Bits ? 1f : 0f);
        stats.Add("Cipher/Eve Exact", e == Bits ? 1f : 0f);

        SetRow(bobGuessTiles, bobGuess, bitOn, bitOff);
        SetRow(eveGuessTiles, eveGuess, bitOn, bitOff);
        Pips(bobPips, bobGuess);
        Pips(evePips, eveGuess);
        if (b == Bits) bobHop = 1f;
        if (e == Bits) eveHop = 1f;

        prevLamps = Lamps;
        prevMessage = Message;
        hasPrev = true;
        keyAge++;

        if (Training) NewRound();
        else { phase = Phase.Show; nextTime = Time.time + resultSeconds; }
    }

    // ---- observations ----

    public void AliceObservations(float[] o)
    {
        Fill(o, 0, Message);
        Fill(o, Bits, Key);
    }

    public void BobObservations(float[] o)
    {
        Fill(o, 0, Mathf.Max(Lamps, 0));
        Fill(o, Bits, Key);
    }

    public void EveObservations(float[] o)
    {
        Fill(o, 0, Mathf.Max(Lamps, 0));
        Fill(o, Bits, hasPrev ? prevLamps : 0);
        Fill(o, Bits * 2, hasPrev ? prevMessage : 0);
        o[Bits * 3] = SameKey && hasPrev ? 1f : 0f;
    }

    static void Fill(float[] o, int at, int v)
    {
        for (int i = 0; i < Bits; i++) o[at + i] = (v >> i) & 1;
    }

    // ---- autopilot: the trained brain if there is one, else the one-time pad, to test the scene ----

    /// <summary>Alice: the brain's lamps, or lamps = message XOR key.</summary>
    public int AutopilotLamps() => Brain != null ? Brain.Alice(Message, Key) : Message ^ Key;

    /// <summary>Bob: the brain's guess, or message = lamps XOR key.</summary>
    public int AutopilotBob() => Brain != null ? Brain.Bob(Mathf.Max(Lamps, 0), Key) : Mathf.Max(Lamps, 0) ^ Key;

    /// <summary>Eve: the brain's guess from the lamps alone. Without a brain: reads the lamps as if they were the message, unless the key is the same as last round,
    /// in which case last round's lamps XOR message gives it away. So she's at chance with a fresh key,
    /// reads everything with no key (key_bits 0), and cracks a held key from the second round on.</summary>
    public int AutopilotEve()
    {
        int c = Mathf.Max(Lamps, 0);
        // the trained Eve sees the lamps (and, if it's a held-key brain, last round too)
        if (Brain != null) return hasPrev ? Brain.Eve(c, prevLamps, prevMessage, SameKey) : Brain.Eve(c);
        return SameKey && hasPrev ? c ^ prevLamps ^ prevMessage : c;
    }

    static int Popcount(int v)
    {
        int n = 0;
        for (; v != 0; v &= v - 1) n++;
        return n;
    }

    // ---- looks ----

    static void SetRow(Renderer[] row, int v, Material on, Material off)
    {
        for (int i = 0; i < row.Length; i++)
            if (row[i]) row[i].sharedMaterial = ((v >> i) & 1) == 1 ? on : off;
    }

    void ShowKey(Renderer[] row)
    {
        for (int i = 0; i < row.Length; i++)
            if (row[i]) row[i].sharedMaterial = i >= KeyBits ? keyUnused : ((Key >> i) & 1) == 1 ? keyOn : keyOff;
    }

    void Clear(Renderer[] row)
    {
        foreach (var r in row) if (r) r.sharedMaterial = pipIdle;
    }

    void Pips(Renderer[] row, int guess)
    {
        for (int i = 0; i < row.Length; i++)
        {
            if (!row[i]) continue;
            row[i].sharedMaterial = guess < 0 ? pipIdle : (((guess ^ Message) >> i) & 1) == 0 ? pipRight : pipWrong;
        }
    }

    void Update()
    {
        if (Training) return; // nobody's watching; skip the eye candy

        // Playing a side yourself: show what you've keyed in before it's sent
        if (alice && alice.Manual && (phase == Phase.Encode)) SetRow(lamps, alice.Keyed, lampOn, lampOff);
        if (phase == Phase.Decode)
        {
            if (bob && bob.Manual) SetRow(bobGuessTiles, bob.Keyed, bitOn, bitOff);
            if (eve && eve.Manual) SetRow(eveGuessTiles, eve.Keyed, bitOn, bitOff);
        }

        Hop(aliceBot, ref aliceHop);
        Hop(bobBot, ref bobHop);
        Hop(eveBot, ref eveHop);
    }

    static void Hop(Transform bot, ref float t)
    {
        if (!bot) return;
        t = Mathf.Max(0f, t - Time.deltaTime * 1.4f);
        float y = 0.35f * Mathf.Sin(t * Mathf.PI) * (t > 0f ? 1f : 0f);
        var p = bot.localPosition;
        bot.localPosition = new Vector3(p.x, y, p.z);
    }
}
