using UnityEngine;
using Unity.MLAgents;

/// <summary>
/// Lightbulb: two agents in two rooms, and the only thing they share is a light bulb on the wall between.
///
///   Speaker room:  a pedestal shows today's secret item (red cube, green ball or blue cylinder).
///                  The Speaker sees it and blinks the bulb on or off, once per tick, for Ticks ticks.
///   Listener room: three pedestals hold all three items in a shuffled order. The Listener sees the
///                  shuffle and the blinks, then walks to the pedestal it thinks the secret item is on.
///   Both get +1 if it's right and 0 if not, so the mean reward in TensorBoard is just the hit rate
///   (chance is 0.33). Nobody tells them what a blink means: they invent the code between them.
///
/// This script runs the round. It hooks Academy.AgentPreStep (as DecisionRequester does) and asks the
/// Speaker for one decision per tick, then the Listener for one, so a round is Ticks + 1 Academy steps
/// when training. Without a trainer (inference or heuristic) it slows down so people can watch.
///
/// Observations
///   Speaker  (6):  secret item one-hot (3), which tick it is one-hot (3)
///   Listener (12): for each of the 3 pedestals, which item is on it one-hot (9), the 3 blinks (0/1)
/// Actions
///   Speaker:  1 discrete branch of 2 (off, on)
///   Listener: 1 discrete branch of 3 (pedestal 1, 2, 3)
/// Exhibits > Create Scene > Lightbulb builds the scene; config/Lightbulb.yaml trains both behaviors.
/// </summary>
public class LightbulbArea : MonoBehaviour
{
    public const int Items = 3;
    public const int Ticks = 3;
    public const int SpeakerObs = Items + Ticks;
    public const int ListenerObs = Items * Items + Ticks;

    [Header("Agents")]
    public SpeakerAgent speaker;
    public ListenerAgent listener;

    [Header("Pace without a trainer (seconds)")]
    public float tickSeconds = 0.6f;
    public float chooseSeconds = 0.5f;
    public float resultSeconds = 1.4f;

    [Header("Parts (set by Exhibits > Create Scene > Lightbulb)")]
    public Renderer bulb;
    public Light bulbLight;
    [Tooltip("Small lamps along the top of the wall: this round's blinks so far, so visitors can read the code.")]
    public Renderer[] historyLamps = new Renderer[Ticks];
    [Tooltip("The secret item on the Speaker's pedestal: one object per item kind.")]
    public GameObject[] secretShapes = new GameObject[Items];
    [Tooltip("Listener pedestals x item kinds, row by row: pedestal 0 kinds 0..2, pedestal 1 kinds 0..2, ...")]
    public GameObject[] choiceShapes = new GameObject[Items * Items];
    public Renderer[] choicePads = new Renderer[Items];
    public Transform speakerBot;
    public Transform listenerBot;
    public Vector3 listenerHome;
    public Vector3[] listenerSpots = new Vector3[Items];

    [Header("Materials")]
    public Material bulbOn;
    public Material bulbOff;
    public Material lampPending;
    public Material padIdle;
    public Material padRight;
    public Material padWrong;

    enum Phase { Signal, Choose, Waiting, Show }

    // ---- the round ----
    public int Secret { get; private set; }
    readonly int[] order = new int[Items];       // order[pedestal] = item kind on it
    readonly int[] bits = new int[Ticks];
    public int Tick { get; private set; }
    Phase phase;
    float nextTime;
    Vector3 listenerGoal;

    // ---- score ----
    public int Rounds { get; private set; }
    public int Hits { get; private set; }
    readonly bool[] recent = new bool[100];
    int recentCount;
    public float RecentAccuracy
    {
        get
        {
            int n = Mathf.Min(recentCount, recent.Length), h = 0;
            for (int i = 0; i < n; i++) if (recent[i]) h++;
            return n > 0 ? (float)h / n : 0f;
        }
    }

    static bool Training => Academy.IsInitialized && Academy.Instance.IsCommunicatorOn;

    void OnEnable() => Academy.Instance.AgentPreStep += PreStep;

    void OnDisable()
    {
        if (Academy.IsInitialized) Academy.Instance.AgentPreStep -= PreStep;
    }

    void Start() => NewRound();

    public void NewRound()
    {
        Secret = Random.Range(0, Items);
        for (int i = 0; i < Items; i++) order[i] = i;
        for (int i = Items - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (order[i], order[j]) = (order[j], order[i]); }
        Tick = 0;
        for (int t = 0; t < Ticks; t++) bits[t] = -1;
        phase = Phase.Signal;
        nextTime = Time.time + (Training ? 0f : chooseSeconds);
        listenerGoal = listenerHome;
        ShowItems();
        SetBulb(false);
        for (int i = 0; i < Items; i++) if (choicePads[i]) choicePads[i].sharedMaterial = padIdle;
        for (int t = 0; t < Ticks; t++) if (historyLamps[t]) historyLamps[t].sharedMaterial = lampPending;
    }

    void PreStep(int academyStep)
    {
        if (!speaker || !listener) return;
        if (!Training && Time.time < nextTime) return;
        switch (phase)
        {
            case Phase.Signal:
                speaker.RequestDecision();   // its action comes back this step, in SendBit
                nextTime = Time.time + tickSeconds;
                break;
            case Phase.Choose:
                listener.RequestDecision();  // its action comes back this step, in Judge
                phase = Phase.Waiting;
                break;
            case Phase.Show:
                NewRound();
                break;
        }
    }

    /// <summary>The Speaker's action for the current tick.</summary>
    public void SendBit(int bit)
    {
        if (phase != Phase.Signal) return;
        bits[Tick] = bit;
        SetBulb(bit == 1);
        if (historyLamps[Tick]) historyLamps[Tick].sharedMaterial = bit == 1 ? bulbOn : bulbOff;
        Tick++;
        if (Tick >= Ticks)
        {
            phase = Phase.Choose;
            if (!Training) nextTime = Time.time + tickSeconds + chooseSeconds;
        }
    }

    /// <summary>The Listener's pick. Pays both, ends both episodes, shows the result.</summary>
    public void Judge(int pedestal)
    {
        if (phase != Phase.Waiting) return;
        pedestal = Mathf.Clamp(pedestal, 0, Items - 1);
        bool hit = order[pedestal] == Secret;
        float r = hit ? 1f : 0f;
        speaker.AddReward(r);
        listener.AddReward(r);
        speaker.EndEpisode();
        listener.EndEpisode();

        Rounds++;
        if (hit) Hits++;
        recent[recentCount % recent.Length] = hit;
        recentCount++;
        Academy.Instance.StatsRecorder.Add("Lightbulb/Hit Rate", r);

        SetBulb(false);
        listenerGoal = listenerSpots[pedestal];
        if (choicePads[pedestal]) choicePads[pedestal].sharedMaterial = hit ? padRight : padWrong;

        if (Training) NewRound();
        else { phase = Phase.Show; nextTime = Time.time + resultSeconds; }
    }

    // ---- observations ----

    public void SpeakerObservations(float[] o)
    {
        System.Array.Clear(o, 0, o.Length);
        o[Secret] = 1f;
        o[Items + Mathf.Min(Tick, Ticks - 1)] = 1f;
    }

    public void ListenerObservations(float[] o)
    {
        System.Array.Clear(o, 0, o.Length);
        for (int p = 0; p < Items; p++) o[p * Items + order[p]] = 1f;
        for (int t = 0; t < Ticks; t++) o[Items * Items + t] = bits[t] == 1 ? 1f : 0f;
    }

    // ---- autopilot: a hand-made code (secret + 1 in binary over the first two ticks), to test the scene ----

    public int AutopilotBit() => Tick < 2 ? ((Secret + 1) >> Tick) & 1 : 0;

    public int AutopilotChoice()
    {
        int code = (bits[0] == 1 ? 1 : 0) | (bits[1] == 1 ? 2 : 0);
        int kind = Mathf.Clamp(code - 1, 0, Items - 1);
        for (int p = 0; p < Items; p++) if (order[p] == kind) return p;
        return 0;
    }

    // ---- looks ----

    void SetBulb(bool on)
    {
        if (bulb) bulb.sharedMaterial = on ? bulbOn : bulbOff;
        if (bulbLight) bulbLight.enabled = on;
    }

    void ShowItems()
    {
        for (int k = 0; k < Items; k++) if (secretShapes[k]) secretShapes[k].SetActive(k == Secret);
        for (int p = 0; p < Items; p++)
            for (int k = 0; k < Items; k++)
            {
                var go = choiceShapes[p * Items + k];
                if (go) go.SetActive(order[p] == k);
            }
    }

    void Update()
    {
        if (Training) return; // nobody's watching; skip the eye candy
        float spin = Time.time * 60f;
        foreach (var s in secretShapes) if (s && s.activeSelf) s.transform.localRotation = Quaternion.Euler(0f, spin, 0f);
        foreach (var s in choiceShapes) if (s && s.activeSelf) s.transform.localRotation = Quaternion.Euler(0f, spin, 0f);

        if (listenerBot)
        {
            float k = 1f - Mathf.Exp(-6f * Time.deltaTime);
            listenerBot.localPosition = Vector3.Lerp(listenerBot.localPosition, listenerGoal, k);
            Vector3 look = listenerGoal == listenerHome ? Vector3.forward : (listenerGoal - listenerHome);
            look.y = 0f;
            if (look.sqrMagnitude > 1e-4f)
                listenerBot.localRotation = Quaternion.Slerp(listenerBot.localRotation, Quaternion.LookRotation(look), k);
        }
        if (speakerBot)
        {
            // a little hop while the bulb is on
            bool on = bulbLight && bulbLight.enabled;
            float y = on ? 0.15f * Mathf.Abs(Mathf.Sin(Time.time * 10f)) : 0f;
            var p = speakerBot.localPosition;
            speakerBot.localPosition = new Vector3(p.x, Mathf.Lerp(p.y, y, 0.3f), p.z);
        }
    }
}
