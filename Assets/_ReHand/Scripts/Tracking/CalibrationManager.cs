using System;
using System.Collections;
using ReHand.Core;
using ReHand.Tasks;
using ReHand.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ReHand.Tracking
{
    /// <summary>
    /// Living-room scenario (scene 00) = calibration:
    ///  1. scene fades in slowly, the rig is placed at the seat;
    ///  2. Noor welcomes and explains; the patient chooses the trained hand on the TV;
    ///  3. neutral sitting posture (for the trunk-lean check);
    ///  4. four movements in order: forward lift, side lift, forward reach, forearm rotation (palm up, then down).
    ///     Each: a star shows where to move, the TV counts the angle/distance and the steadiness,
    ///     the value is taken when the patient HOLDS STILL for holdSeconds, then ✓ + sound + praise;
    ///  5. results saved (patient_profile.json + SessionReport "CAL");
    ///  6. Noor says we are ready for the kitchen and the door marker appears.
    /// Grip and pinch baselines are not measured here (profile defaults / previous values stay).
    /// </summary>
    public class CalibrationManager : MonoBehaviour
    {
        enum Phase { ForwardLift, SideLift, Reach, PalmUp, PalmDown }

        [Header("References")]
        [SerializeField] HandSource handSource;
        [SerializeField] ScreenFader fader;
        [Tooltip("Floor point under the patient's eyes (the armchair). Forward = toward the TV.")]
        [SerializeField] Transform seatPoint;
        [SerializeField] NoorAvatar noor;
        [SerializeField] CalibrationDisplay display;
        [SerializeField] StarTarget star;
        [Tooltip("Optional check sound; a soft generated chime is used if empty.")]
        [SerializeField] AudioClip checkSound;

        [Header("Movement rules")]
        [Tooltip("The patient decides the maximum: the value is recorded when he presses (trigger with controllers, " +
                 "pinch with hands, either hand). Off = also record automatically after holding still.")]
        [SerializeField] bool recordOnPressOnly = true;
        [Tooltip("Only when recordOnPressOnly is off: hold still this long to record the value (s).")]
        [SerializeField] float holdSeconds = 2f;
        [Tooltip("Hand slower than this counts as still (m/s).")]
        [SerializeField] float steadyHandSpeed = 0.06f;
        [Tooltip("Value changing slower than this counts as still (deg/s, or cm/s for reach).")]
        [SerializeField] float steadyValueRate = 10f;
        [Tooltip("Give up a try after this many seconds and use the best value seen.")]
        [SerializeField] float tryTimeout = 60f;
        [SerializeField] float neutralSeconds = 3f;
        [SerializeField] float smoothing = 0.15f;
        [SerializeField] float sceneFadeInSeconds = 2.5f;

        [Header("Pre-session screen (therapist)")]
        [Tooltip("Show the therapist's setup screen (hand, tasks on/off, start levels) before the calibration.")]
        [SerializeField] bool showSessionSetup = true;
        [Tooltip("Same asset the tasks use (Assets/_ReHand/Settings/TherapistSettings).")]
        [SerializeField] TherapistSettings therapistSettings;

        [Header("Next room")]
        [SerializeField] string nextSceneName = "01_Kitchen";
        [SerializeField] StationMarker doorMarker;
        [SerializeField] string doorLabel = "المطبخ";

        /// <summary>For NoorCoach / logs: (stepName, detail).</summary>
        public static event Action<string, string> StepChanged;

        public bool IsFinished { get; private set; }

        PatientProfile m_Profile;
        bool m_HandChosen;
        bool m_UsePrevious;
        bool m_Loading;
        float m_NextHintTime;
        bool m_SkipMovement;                      // editor test key
        readonly System.Collections.Generic.List<string> m_Skipped = new System.Collections.Generic.List<string>();

        // Therapist panel state (pushed every frame in Update).
        string m_PanelStep = "البداية";
        int m_PanelIndex = -1;
        string m_PanelTitle = "";
        string m_PanelValue = "--";
        string m_PanelBest = "--";
        float m_PanelSteady;
        int m_PanelTry;
        readonly System.Collections.Generic.List<(string label, string value)> m_PanelRows =
            new System.Collections.Generic.List<(string label, string value)>();

        static readonly string[] k_MovementTitles =
        {
            "رفع الذراع للأمام",
            "رفع الذراع للجانب",
            "مدّ اليد للأمام",
            "قلب الكف"
        };

        // ---------- Unity ----------

        void Awake()
        {
            if (handSource == null) handSource = HandSource.Instance;
        }

        void Start()
        {
            StartCoroutine(Run());
        }

        void Update()
        {
            PushTherapistPanel();
        }

        /// <summary>Calibration values for the therapist panel (corner of the view).</summary>
        void PushTherapistPanel()
        {
            if (m_Profile == null) return;
            m_PanelRows.Clear();
            if (IsFinished)
            {
                m_PanelRows.Add(("اليد", m_Profile.AffectedHandArabic));
                m_PanelRows.Add(("رفع للأمام", $"{m_Profile.maxShoulderElevationDeg:0}°"));
                m_PanelRows.Add(("رفع للجانب", $"{m_Profile.maxSideElevationDeg:0}°"));
                m_PanelRows.Add(("مدّ اليد", $"{m_Profile.maxReachM * 100f:0} سم"));
                m_PanelRows.Add(("الكف أعلى/أسفل", $"{m_Profile.maxSupinationDeg:0}° / {m_Profile.maxPronationDeg:0}°"));
                if (m_Skipped.Count > 0) m_PanelRows.Add(("تُخطّي", string.Join(", ", m_Skipped)));
                TherapistPanel.Show("نتائج المعايرة", m_PanelRows);
                return;
            }

            m_PanelRows.Add(("الخطوة", m_PanelStep));
            m_PanelRows.Add(("اليد", m_HandChosen ? m_Profile.AffectedHandArabic : "لم تُختر بعد"));
            if (m_PanelIndex >= 0)
            {
                m_PanelRows.Add(("الحركة", $"{m_PanelIndex + 1}/4"));
                m_PanelRows.Add(("الآن", m_PanelValue));
                m_PanelRows.Add(("الأفضل", m_PanelBest));
                m_PanelRows.Add(("الثبات", $"{m_PanelSteady:0.0}/{holdSeconds:0}s"));
                if (m_PanelTry > 0) m_PanelRows.Add(("المحاولة", $"{m_PanelTry}/2"));
            }
            TherapistPanel.Show(m_PanelIndex >= 0 ? m_PanelTitle : "المعايرة", m_PanelRows);
        }

#if UNITY_EDITOR
        /// <summary>Editor test key: finish the current movement now (keeps the best valid value, else the old baseline).</summary>
        public void DebugSkipMovement()
        {
            if (m_PanelIndex < 0 || IsFinished) return;
            m_SkipMovement = true;
        }
#endif

        // ---------- Buttons (TV) and door ----------

        public void ChooseLeftHand() => ChooseHand(HandSide.Left);
        public void ChooseRightHand() => ChooseHand(HandSide.Right);

        /// <summary>Returning patient: keep the saved baseline and skip the movements.</summary>
        public void UsePreviousCalibration()
        {
            if (m_HandChosen) return;
            m_UsePrevious = true;
            m_HandChosen = true;
        }

        /// <summary>Door marker: go to the kitchen (only after the scenario is finished).</summary>
        public void FinishAndContinue()
        {
            if (!IsFinished || m_Loading) return;
            m_Loading = true;
            StartCoroutine(LoadNext());
        }

        void ChooseHand(HandSide side)
        {
            if (m_HandChosen) return;
            m_Profile.affectedSide = side;   // = affectedHandIsRight
            m_Profile.Save();                // keep the choice even if calibration is not finished; also sets Current
            m_HandChosen = true;
        }

        // ---------- Scenario ----------

        IEnumerator Run()
        {
            SessionReport.BeginSessionIfNeeded();
            m_Profile = PatientProfile.Current.Clone();

            if (doorMarker != null)
            {
                doorMarker.BindAction(FinishAndContinue, doorLabel);
                doorMarker.SetState(StationMarker.MarkerState.Hidden);
            }
            if (star != null) star.Hide();
            if (display != null)
            {
                display.ShowWelcome("أهلاً بك");
                display.SetProgress(0, -1);
            }

            // 1. Fade in at the seat.
            yield return null; // first tracked pose
            if (fader != null) fader.SetBlack();
            if (handSource != null)
            {
                if (seatPoint != null) RoomFlow.PlaceRig(handSource.Origin, seatPoint);
                else RoomFlow.EnsureSeatedHeadHeight(handSource.Origin);
            }
            if (fader != null) yield return fader.FadeIn(sceneFadeInSeconds);

            // 1b. Therapist's pre-session screen: hand, tasks on/off, start levels.
            bool fromSetup = false;
            HandSide setupSide = m_Profile.affectedSide;
            if (showSessionSetup)
            {
                Step("setup");
                m_PanelStep = "إعدادات الأخصائي";
                // Empty TV text and hidden corner panel so nothing overlaps the start / settings screens.
                if (display != null) display.ShowWelcome("");
                bool panelWasVisible = ReHand.UI.TherapistPanel.Visible;
                ReHand.UI.TherapistPanel.Visible = false;
#if UNITY_EDITOR
                if (therapistSettings == null)
                    therapistSettings = UnityEditor.AssetDatabase.LoadAssetAtPath<TherapistSettings>("Assets/_ReHand/Settings/TherapistSettings.asset");
#endif
                bool hasSaved = PatientProfile.HasSavedProfile && PatientProfile.Current.isCalibrated;
                bool usePrev = false, opened = false;
                // Start screen: settings open only when the therapist presses the small button.
                yield return SessionSetupScreen.Gate(seatPoint != null ? seatPoint : transform, therapistSettings, hasSaved,
                    (o, side, prev) => { opened = o; setupSide = side; usePrev = prev; });
                ReHand.UI.TherapistPanel.Visible = panelWasVisible;
                if (opened)
                {
                    fromSetup = true;
                    if (usePrev) UsePreviousCalibration();
                    else ChooseHand(setupSide);
                }
                if (display != null) display.ShowWelcome("أهلاً بك");
            }

            // 2. Welcome, explain, choose hand.
            Step("welcome");
            yield return Say("LR_WELCOME");
            yield return Say("LR_EXPLAIN");

            Step("choose_hand");
            m_PanelStep = "اختيار اليد";
            bool hasPrevious = PatientProfile.HasSavedProfile && PatientProfile.Current.isCalibrated;
            if (!m_HandChosen) // already chosen on the therapist's screen
            {
                if (display != null) display.ShowChooseHand(hasPrevious);
                SayNoWait("LR_ASK_HAND");
                while (!m_HandChosen) yield return null;
            }

            if (m_UsePrevious)
            {
                PatientProfile.SetCurrent(PatientProfile.LoadOrDefault());
                m_Profile = PatientProfile.Current;
                if (fromSetup && m_Profile.affectedSide != setupSide)
                {
                    m_Profile.affectedSide = setupSide; // the therapist's choice wins
                    m_Profile.Save();
                }
            }

            // Noor names the chosen hand; the star and all measuring use only this hand.
            if (noor != null) noor.StopSpeaking();
            if (display != null) display.ShowWelcome("سنتمرن باليد " + m_Profile.AffectedHandArabic);
            yield return Say(m_Profile.affectedHandIsRight ? "LR_HAND_RIGHT" : "LR_HAND_LEFT");

            if (!m_UsePrevious)
            {
                // 3. Neutral posture.
                Step("neutral");
                m_PanelStep = "الجلسة المستقيمة";
                if (display != null) display.ShowWelcome("اجلس مستقيماً");
                yield return Say("LR_SIT_STRAIGHT", 0f);
                yield return MeasureNeutral();

                // 4. Four movements.
                for (int i = 0; i < 4; i++)
                    yield return RunMovement(i);

                // 5. Save.
                m_Profile.isCalibrated = true;
                m_Profile.calibratedAtUtc = DateTime.UtcNow.ToString("o");
                m_Profile.Save();
                SessionReport.AddTaskResult(BuildReport(m_Profile));
            }

            m_PanelIndex = -1;
            m_PanelStep = "الحفظ";
            Step("saved");
            if (display != null)
            {
                display.SetProgress(4, -1);
                display.ShowSummary(Summary(m_Profile));
            }
            yield return Say("LR_SAVED");

            // 6. Ready for the kitchen.
            Step("ready");
            IsFinished = true;
            ShowReportPanel();
            if (doorMarker != null) doorMarker.SetState(StationMarker.MarkerState.Recommended);
            yield return Say("LR_READY_KITCHEN");
        }

        /// <summary>Session report (calibration results) to the front-right of the patient, beside the TV.</summary>
        void ShowReportPanel()
        {
            Transform seat = seatPoint != null ? seatPoint : transform;
            Vector3 eye = seat.TransformPoint(new Vector3(0f, RoomFlow.SeatedEyeHeight, 0f));
            Vector3 pos = seat.TransformPoint(new Vector3(1.05f, 1.2f, 1.25f));
            ReportPanel.ShowAt(pos, eye);
        }

        IEnumerator RunMovement(int index)
        {
            Step("movement_" + (index + 1));
            m_SkipMovement = false;
            m_PanelIndex = index;
            m_PanelTitle = k_MovementTitles[index];
            m_PanelStep = "شرح نور";
            m_PanelValue = "--";
            m_PanelBest = "--";
            m_PanelSteady = 0f;
            m_PanelTry = 0;
            if (display != null)
            {
                display.SetProgress(index, index);
                display.ShowMovement(k_MovementTitles[index]);
            }

            Phase[] phases = index switch
            {
                0 => new[] { Phase.ForwardLift },
                1 => new[] { Phase.SideLift },
                2 => new[] { Phase.Reach },
                _ => new[] { Phase.PalmUp, Phase.PalmDown }
            };

            if (star != null) star.Show(StarPosition(phases[0]));
            yield return Say("LR_M" + (index + 1) + "_INTRO", 0.2f);

            foreach (var phase in phases)
            {
                if (phase == Phase.PalmDown)
                {
                    if (display != null) display.SetTitle(k_MovementTitles[3] + " للأسفل");
                    yield return Say("LR_M4_DOWN", 0.2f);
                }
                else if (phase == Phase.PalmUp && display != null)
                {
                    display.SetTitle(k_MovementTitles[3] + " للأعلى");
                }

                float result = -1f;
                m_PanelBest = "--";
                for (int attempt = 0; attempt < 2 && result < 0f && !m_SkipMovement; attempt++)
                {
                    if (attempt > 0) yield return Say("LR_TRY_AGAIN");
                    if (star != null && !star.gameObject.activeSelf) star.Show(StarPosition(phase));
                    m_PanelTry = attempt + 1;
                    m_PanelStep = "القياس";
                    yield return MeasurePhase(phase, r => result = r);
                }

                if (result >= 0f) Apply(phase, result);
                else Debug.LogWarning($"[Calibration] {phase}: no valid value, keeping {Describe(phase)}.");
            }

            if (m_SkipMovement)
            {
                m_Skipped.Add("M" + (index + 1));
                Debug.Log($"[Calibration] Movement {index + 1} skipped with the editor test key.");
            }
            m_PanelStep = "تمّت";

            // ✓ + sound + praise.
            if (display != null)
            {
                display.ShowCheck(true);
                display.SetProgress(index + 1, -1);
            }
            PlayCheckSound();
            if (star != null) star.Celebrate();
            yield return Say("LR_DONE_" + (index + 1), 0.6f);
        }

        // ---------- Measuring ----------

        IEnumerator MeasureNeutral()
        {
            if (handSource == null) yield break;
            Vector3 sumHead = Vector3.zero, sumFwd = Vector3.zero;
            int n = 0;
            float t = 0f;
            while (t < neutralSeconds)
            {
                t += Time.deltaTime;
                sumHead += handSource.HeadLocalPosition;
                sumFwd += Vector3.ProjectOnPlane(handSource.HeadLocalForward, Vector3.up);
                n++;
                if (display != null) display.ShowWelcome($"اثبت... {Mathf.CeilToInt(neutralSeconds - t)}");
                yield return null;
            }
            if (n > 0)
            {
                m_Profile.neutralHeadLocal = sumHead / n;
                m_Profile.neutralHeadForwardLocal = sumFwd.sqrMagnitude > 0.0001f ? sumFwd.normalized : Vector3.forward;
                PatientProfile.SetCurrent(m_Profile); // trunk-lean check uses the new neutral from now on
            }
        }

        /// <summary>
        /// Runs one try. The PATIENT decides his maximum: the current value is recorded when he presses
        /// (trigger with controllers / pinch with hands, either hand). No minimum and no target to reach;
        /// the star is only a guide. A press is refused only when the hand is not seen or the trunk leans
        /// (Noor asks to sit back). If recordOnPressOnly is off, holding still for holdSeconds also records.
        /// On timeout the best value seen is used. Callback gets -1 if nothing was seen.
        /// </summary>
        IEnumerator MeasurePhase(Phase phase, Action<float> done)
        {
            var hs = handSource;
            if (hs == null) { done(-1f); yield break; }
            var side = m_Profile.affectedSide;

            float t = 0f, steady = 0f, best = -1f;
            float smooth = 0f; bool hasSmooth = false;
            float lastValue = 0f;
            Vector3 lastHand = Vector3.zero; bool hasLast = false;
            float handSpeed = 0f;
            bool pressHeld = true; // ignore a press that is still held from before (e.g. the hand button)

            while (t < tryTimeout)
            {
                if (m_SkipMovement) { done(best); yield break; } // editor test key

                float dt = Mathf.Max(Time.deltaTime, 0.0001f);
                t += dt;
                string hint = "";

                bool pressNow = hs.IsPinching(HandSide.Left) || hs.IsPinching(HandSide.Right);
                bool pressed = pressNow && !pressHeld;
                pressHeld = pressNow;

                if (!hs.TryGetHandPose(side, out Pose hand))
                {
                    steady = 0f;
                    hasLast = false;
                    if (pressed) SayNow("LR_NO_HAND");
                    else Hint("LR_NO_HAND");
                    m_PanelValue = "لا أرى اليد";
                    m_PanelSteady = 0f;
                    if (display != null) display.SetLive("--", BestText(phase, best), 0f, "لا أرى يدك");
                    yield return null;
                    continue;
                }

                float raw = Value(phase, hand, out bool directionOk);
                float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, smoothing));
                smooth = hasSmooth ? Mathf.Lerp(smooth, raw, k) : raw;
                hasSmooth = true;

                if (hasLast)
                    handSpeed = Mathf.Lerp(handSpeed, (hand.position - lastHand).magnitude / dt, k);
                float rate = hasLast ? Mathf.Abs(smooth - lastValue) / dt : 0f;
                lastHand = hand.position;
                lastValue = smooth;
                hasLast = true;

                bool leaning = phase != Phase.PalmUp && phase != Phase.PalmDown && hs.IsTrunkLeaning;

                // Press = "this is my maximum". Only posture can refuse it.
                if (pressed)
                {
                    if (leaning)
                    {
                        SayNow("LR_LEAN");
                    }
                    else
                    {
                        done(Mathf.Max(0f, smooth));
                        yield break;
                    }
                }

                // Hints only; they never block the press.
                if (leaning) { hint = "ظهرك على الكرسي"; Hint("LR_LEAN"); }
                else if (!directionOk) hint = DirectionHint(phase);
                else hint = recordOnPressOnly ? "عند أقصى حد: اضغط الزر أو اقرص" : "";

                // Best value (used if the time runs out without a press).
                bool counts = directionOk && !leaning && smooth >= MinValue(phase);
                if (counts) best = Mathf.Max(best, smooth);

                // Steadiness: shown on the TV/star; records by itself only if recordOnPressOnly is off.
                bool still = handSpeed < steadyHandSpeed && rate < steadyValueRate * RateScale(phase);
                if (!leaning && still) steady += dt;
                else steady = Mathf.Max(0f, steady - 2f * dt); // forgiving: small wobble does not reset

                m_PanelValue = Format(phase, smooth) + (leaning ? " (ميلان)" : "");
                m_PanelBest = best < 0f ? "--" : Format(phase, best);
                m_PanelSteady = Mathf.Min(steady, holdSeconds);

                if (star != null) star.SetProgress(steady / holdSeconds);
                if (display != null)
                    display.SetLive(Format(phase, smooth), BestText(phase, best), steady / holdSeconds, hint);

                if (!recordOnPressOnly && counts && steady >= holdSeconds)
                {
                    done(smooth);
                    yield break;
                }
                yield return null;
            }

            done(best); // timeout: best value seen or -1
        }

        /// <summary>Measured value of a phase, in degrees (lifts, wrist) or metres (reach).</summary>
        float Value(Phase phase, Pose hand, out bool directionOk)
        {
            var hs = handSource;
            var side = m_Profile.affectedSide;
            Vector3 shoulder = RehabMath.ShoulderPos(hs.Head, side);
            Vector3 arm = hand.position - shoulder;
            Vector3 fwd = SeatForward();
            Vector3 outward = Vector3.Cross(Vector3.up, fwd) * (side == HandSide.Right ? 1f : -1f);
            float f = Vector3.Dot(arm, fwd);
            float s = Vector3.Dot(arm, outward);
            float horizontal = new Vector2(f, s).magnitude;
            directionOk = true;

            switch (phase)
            {
                case Phase.ForwardLift:
                    // Arm mostly in front (or nearly vertical).
                    directionOk = horizontal < 0.12f || f >= Mathf.Abs(s) * 0.8f;
                    return RehabMath.ShoulderElevation(shoulder, hand.position);
                case Phase.SideLift:
                    directionOk = horizontal < 0.12f || s >= Mathf.Abs(f) * 0.8f;
                    return RehabMath.ShoulderElevation(shoulder, hand.position);
                case Phase.Reach:
                    directionOk = f > 0f;
                    return RehabMath.ReachDistance(shoulder, hand.position);
                case Phase.PalmUp:
                    return hs.GetWristRoll(side);
                default: // PalmDown
                    return -hs.GetWristRoll(side);
            }
        }

        static float MinValue(Phase p) => p switch
        {
            Phase.ForwardLift => 30f,
            Phase.SideLift => 30f,
            Phase.Reach => 0.2f,
            _ => 15f
        };

        /// <summary>Reach is in metres: scale the deg/s steadiness limit to ~cm/s.</summary>
        static float RateScale(Phase p) => p == Phase.Reach ? 0.004f : 1f;

        static string DirectionHint(Phase p) => p switch
        {
            Phase.ForwardLift => "ارفع ذراعك للأمام",
            Phase.SideLift => "ارفع ذراعك للجانب",
            _ => "مدّ يدك للأمام"
        };

        static string Format(Phase p, float v) => p == Phase.Reach ? $"{v * 100f:0} سم" : $"{v:0}°";

        static string BestText(Phase p, float best) => best < 0f ? "" : "الأفضل: " + Format(p, best);

        void Apply(Phase p, float v)
        {
            switch (p)
            {
                case Phase.ForwardLift: m_Profile.maxShoulderElevationDeg = Mathf.Clamp(v, 10f, 180f); break;
                case Phase.SideLift: m_Profile.maxSideElevationDeg = Mathf.Clamp(v, 10f, 180f); break;
                case Phase.Reach: m_Profile.maxReachM = Mathf.Clamp(v, 0.15f, 1f); break;
                case Phase.PalmUp: m_Profile.maxSupinationDeg = Mathf.Clamp(v, 0f, 90f); break;
                case Phase.PalmDown: m_Profile.maxPronationDeg = Mathf.Clamp(v, 0f, 90f); break;
            }
        }

        string Describe(Phase p) => p switch
        {
            Phase.ForwardLift => $"{m_Profile.maxShoulderElevationDeg:0}°",
            Phase.SideLift => $"{m_Profile.maxSideElevationDeg:0}°",
            Phase.Reach => $"{m_Profile.maxReachM:0.00} m",
            Phase.PalmUp => $"{m_Profile.maxSupinationDeg:0}°",
            _ => $"{m_Profile.maxPronationDeg:0}°"
        };

        // ---------- Star placement ----------

        /// <summary>Where the star floats: only a guide for the direction, at the current baseline (not a target to reach).</summary>
        Vector3 StarPosition(Phase phase)
        {
            var hs = handSource;
            var side = m_Profile.affectedSide;
            Vector3 shoulder = hs != null && hs.Head != null ? RehabMath.ShoulderPos(hs.Head, side) : transform.position;
            Vector3 fwd = SeatForward();
            Vector3 outward = Vector3.Cross(Vector3.up, fwd) * (side == HandSide.Right ? 1f : -1f);
            float reach = Mathf.Clamp(m_Profile.maxReachM, 0.35f, 0.7f);

            switch (phase)
            {
                case Phase.ForwardLift: return shoulder + Arm(fwd, Mathf.Clamp(m_Profile.maxShoulderElevationDeg, 45f, 150f), reach);
                case Phase.SideLift: return shoulder + Arm(outward, Mathf.Clamp(m_Profile.maxSideElevationDeg, 45f, 150f), reach);
                case Phase.Reach: return shoulder + fwd * reach + Vector3.down * 0.05f;
                default: return shoulder + fwd * (reach * 0.75f) + Vector3.down * 0.2f; // hand in front for the wrist
            }
        }

        /// <summary>Point at 'length' from the shoulder, 'elevationDeg' from straight down, toward 'dir'.</summary>
        static Vector3 Arm(Vector3 dir, float elevationDeg, float length)
        {
            float a = Mathf.Clamp(elevationDeg, 0f, 170f) * Mathf.Deg2Rad;
            return dir * (Mathf.Sin(a) * length) + Vector3.down * (Mathf.Cos(a) * length);
        }

        Vector3 SeatForward()
        {
            Transform t = seatPoint != null ? seatPoint : transform;
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        // ---------- Noor helpers ----------

        IEnumerator Say(string id, float pauseAfter = 0.4f)
        {
            if (noor != null) yield return noor.SayAndWait(id, pauseAfter);
        }

        void SayNoWait(string id)
        {
            if (noor != null) noor.Say(id);
        }

        /// <summary>Answer to a press right away (interrupts a hint), at most every 2 s.</summary>
        void SayNow(string id)
        {
            if (noor == null || Time.time < m_NextHintTime - 4f) return;
            m_NextHintTime = Time.time + 6f;
            noor.Say(id);
        }

        /// <summary>Short hint, at most every 6 s and never over another sentence.</summary>
        void Hint(string id)
        {
            if (noor == null || noor.IsSpeaking || Time.time < m_NextHintTime) return;
            m_NextHintTime = Time.time + 6f;
            noor.Say(id);
        }

        void PlayCheckSound()
        {
            var clip = checkSound != null ? checkSound : ProceduralAudio.Chime;
            if (star != null && star.Audio != null) star.Audio.PlayOneShot(clip);
            else if (star != null) AudioSource.PlayClipAtPoint(clip, star.transform.position, 0.8f);
        }

        void Step(string name)
        {
            StepChanged?.Invoke(name, "");
        }

        // ---------- Report / summary ----------

        TaskResult BuildReport(PatientProfile p)
        {
            var r = new TaskResult
            {
                taskId = "CAL",
                taskName = "المعايرة",
                sceneName = SceneManager.GetActiveScene().name,
                success = true,
                attemptsUsed = 1,
                successOnAttempt = 1
            };
            r.bestValues.Add(new BestValue { key = "shoulderElevationDeg", value = p.maxShoulderElevationDeg, unit = "deg" });
            r.bestValues.Add(new BestValue { key = "sideElevationDeg", value = p.maxSideElevationDeg, unit = "deg" });
            r.bestValues.Add(new BestValue { key = "reachCm", value = p.maxReachM * 100f, unit = "cm" });
            r.bestValues.Add(new BestValue { key = "supinationDeg", value = p.maxSupinationDeg, unit = "deg" });
            r.bestValues.Add(new BestValue { key = "pronationDeg", value = p.maxPronationDeg, unit = "deg" });
            foreach (var s in m_Skipped)
                r.failReasons.Add(s + " skipped with the editor test key (old/default value kept)");
            r.needsTherapistReview = m_Skipped.Count > 0;
            return r;
        }

        static string Summary(PatientProfile p)
        {
            string hand = p.AffectedHandArabic;
            return
                $"اليد المتمرنة: {hand}\n" +
                $"رفع الذراع للأمام: {p.maxShoulderElevationDeg:0}°\n" +
                $"رفع الذراع للجانب: {p.maxSideElevationDeg:0}°\n" +
                $"مدّ اليد: {p.maxReachM * 100f:0} سم\n" +
                $"قلب الكف للأعلى / للأسفل: {p.maxSupinationDeg:0}° / {p.maxPronationDeg:0}°";
        }

        IEnumerator LoadNext()
        {
            SessionReport.Save();
            if (fader != null) yield return fader.FadeOut();
            if (string.IsNullOrEmpty(nextSceneName))
            {
                Debug.LogError("[CalibrationManager] nextSceneName is empty.");
                m_Loading = false;
                yield break;
            }
            SceneManager.LoadScene(nextSceneName);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            StepChanged = null;
        }
    }
}
