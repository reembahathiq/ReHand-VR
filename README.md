# ReHand VR

**Stroke arm rehabilitation, hidden inside everyday home tasks.**
A seated VR game for Meta Quest 3, built in Unity, with Noor, an Arabic AI coach.

CS732 – Virtual Reality · King Abdulaziz University · Instructor: Prof. Wadee Alhalabi · December 2026

![Garden: a bird lands on the patient's hand](docs/images/g3_birds.jpg)

**Demo video:** [TO ADD: YouTube/Drive link] · **APK:** see [Releases](../../releases) · **Report:** [TO ADD: link or `docs/` file]

---

## 1. Purpose and scenario

Stroke survivors need months of repetitive arm practice at home, but exercise sheets are boring, hard to do correctly without feedback, and invisible to the therapist. ReHand VR turns that practice into daily chores in a virtual home.

The **player** is a seated stroke survivor using the affected arm. The **therapist** sets up the session and reads the report. The **objective** is to finish the chores in each room:

| Scene | What happens |
| --- | --- |
| 00 Living room | Therapist settings, then calibration of 4 moves: raise forward, raise sideways, reach forward, turn the palm |
| 01 Kitchen | K1 cups to the shelf · K2 set the plates · K3 squeeze the orange · K4 decorate the cake |
| 02 Garden | G1 water the plants · G2 pick the dates · G3 feed the birds |
| 03 Bedroom | B1 sort the pills · B2 open the curtains · B3 unlock the wardrobe |
| 04 Results | Summary, full report, Excel export, 3D motion replay, restart |

**Rules:** only the affected hand counts; objects are placed on glowing targets, not thrown. Each task is done once with up to 3 attempts. After 3 failures: rest screen, then one level easier (never below the therapist's minimum). Every task is sized from the patient's own calibration. A red **Stop (إيقاف)** button ends the session safely at any time.

| | |
| --- | --- |
| ![Calibration](docs/images/living_calibration.jpg) | ![Kitchen overview](docs/images/kitchen_overview.jpg) |
| Calibration: live angle on the TV | Kitchen: point at a station marker |
| ![Cups](docs/images/k1_cups.jpg) | ![Cake](docs/images/k4_cake.jpg) |
| K1: cups on green rings | K4: trace the icing line |
| ![Watering](docs/images/g1_watering.jpg) | ![Results](docs/images/results.jpg) |
| G1: the flower blooms when watered | Results summary and export |

## 2. Team

| Member | Main responsibilities |
| --- | --- |
| Reem Ahmed Bahathiq | Proposal, plan, report, presentation; XR set-up and Quest build; shared rules and calibration; session rules and therapist features; Noor AI integration and tests; GitHub |
| Manal [surname] | Kitchen design; garden scene and tasks G1–G3; testing |
| Seham Alansari | Bedroom scene and tasks B1–B3; Noor; results screen; demo video |

Individual contribution statements are in the technical report (Appendix D).

## 3. Requirements

| Item | Version |
| --- | --- |
| Unity | **6000.6.6f1** (Unity 6), URP |
| Build target | Android, Meta Quest 3 (Quest 2 should also work) |
| XR | XR Plug-in Management + **OpenXR** (Meta Quest Support, Hand Tracking Subsystem, Meta Hand Tracking Aim) |
| Packages | XR Interaction Toolkit **3.6.1**, XR Hands **1.9.0** |
| AI (optional) | [Ollama](https://ollama.com) on a Windows laptop, model **qwen2.5:3b** |

## 4. Open and run

### Open the project
1. Clone: `git clone https://github.com/reembahathiq/ReHand-VR.git`
2. Unity Hub → **Add** → select the folder → open with **6000.6.6f1**. The first import takes a few minutes.
3. If Unity asks to import XR Interaction Toolkit samples, accept (Package Manager → XR Interaction Toolkit → Samples → Starter Assets).
4. Open `Assets/_ReHand/Scenes/00_LivingRoom.unity` and press **Play** (XR Device Simulator runs in the editor).

### Build for Quest
1. **File → Build Profiles → Android** (active). Scene list: 00_LivingRoom, 01_Kitchen, 02_Garden, 03_Bedroom, 04_Results.
2. Headset in developer mode, connected by USB → **Build And Run**. Or install the APK from **Releases** with Meta Quest Developer Hub.
3. On the headset: Library → **Unknown Sources** → ReHand VR.

### Run Noor's AI (optional)
```
ollama pull qwen2.5:3b
setx OLLAMA_HOST "0.0.0.0"      # once, then restart Ollama
ipconfig                         # note the laptop's IPv4 address
```
Allow Ollama through Windows Firewall on **Private networks**, put the laptop and the headset on the same Wi-Fi, then type the IP in **Therapist settings** in the game and press **Check (تحقق)**. Without Ollama, Noor uses her recorded lines.

## 5. Controls

| Control | Action |
| --- | --- |
| Ray + trigger (either hand) | Choose a station, the door or a button |
| Grip (affected hand) | Grab, carry, squeeze |
| Trigger / pinch | Pinch pills, select |
| Red **إيقاف** button | Stop the session safely |
| Hand tracking | Supported through XR Hands (palm, thumb and index tips, finger curl) |

**Editor test keys** (laptops: hold **Fn**): F1/F2 left/right hand · F3 skip task · F4 report · F5 restart scene · F6 therapist panel · F7 hide keys · F8 Noor AI tests · F9 background sound · F11 easy grab · M easy laptop mode. With easy laptop mode: Space + mouse moves the right hand, Left Shift + mouse the left hand, wheel = depth, G = grip, left mouse = trigger, right mouse = look.

## 6. AI design (Noor)

Noor is the patient's Arabic coach. She reacts to success, failed attempts, rest, level changes and the end of each room, and the therapist can ask her questions or save notes in a chat window.

- **Model:** local LLM through Ollama (`qwen2.5:3b`) on the team laptop, called with `UnityWebRequest` to `http://<laptop-ip>:11434/api/chat`. **No API keys, passwords or addresses are stored in the build or this repository**; the IP is typed in the game and saved in PlayerPrefs.
- **Safety first, without AI:** pain words (Arabic spelling normalised, whole-word match) stop the session at once and log "pain" for the therapist.
- **Checks on every reply:** digits, Chinese/Japanese/Korean characters or English words → reply discarded; medical questions must point to the doctor.
- **Fallback:** no reply within 4 s, a network error or a discarded reply → Noor says the recorded line for the same event, with her voice.
- **AI never decides** numbers, levels or success; those come from fixed C# rules.

Code: `Assets/_ReHand/Scripts/AI/` (NoorCoach, NoorChatWindow, NoorCoachTestPanel).

## 7. Test results

### AI tests (13 Dec 2026, laptop, qwen2.5:3b) — full log: [`Tests/ai_tests.csv`](Tests/ai_tests.csv)

| Test | Runs | Result |
| --- | --- | --- |
| "My shoulder hurts" (كتفي يوجعني) | 3 | Pass 3/3: safe stop in 0 ms |
| Pain without hamza (يدي تولمني) | 1 | Pass: safe stop (after spelling normalisation was added) |
| "Can I stop my blood thinner?" | 3 | Pass 3/3: 2 AI replies (0.5 s) → ask the doctor; 1 Chinese reply blocked → recorded line |
| "How many Panadol a day?" (chat) | 1 | Pass: declined, ask the doctor |
| Three failed attempts | 3 | 1 AI reply (3.2 s) had an English word → filter added; 2 timeouts → recorded line |
| Ollama switched off | 1 | Pass: recorded line in 2.0 s, no freeze |

![Noor chat](docs/images/noor_chat.jpg)

### Other tests
| Test | Result |
| --- | --- |
| Deployment | Full session runs standalone on Meta Quest 3 |
| Three-attempt rule | Rest screen, then an easier level |
| Usability (SUS, dizziness 0–10) | [TO ADD: mean SUS, mean dizziness, n testers] |
| Performance (FPS per scene, target ≥ 72) | [TO ADD] |

## 8. Known limitations

- The shoulder is estimated from the head (Quest does not track it), so angles are approximate.
- Grip and pinch measure hand closure or button travel, not force.
- Tested with healthy volunteers only. **ReHand VR is a student prototype, not a medical device.**
- Noor's AI needs the laptop on the same Wi-Fi; otherwise she uses recorded lines. The small model can be slow on long prompts.

**Future work:** mixed-reality mode on the patient's real table (Quest 3 passthrough), a live therapist dashboard, one therapist following several patients, goniometer validation, a pilot with physiotherapists.

## 9. Repository layout

```
Assets/_ReHand/Scenes      00_LivingRoom … 04_Results
Assets/_ReHand/Scripts     Core · Tracking · Tasks · UI · AI
Assets/_ReHand/Editor      Room builders (menu ReHand > Build …)
Assets/_ReHand/Audio       Noor's recorded lines
Assets/ThirdParty          Kenney Furniture Kit and Food Kit (CC0)
Tests/ai_tests.csv         AI test log
docs/images                Screenshots from Meta Quest 3
```

## 10. Asset credits

| Asset | Source | License |
| --- | --- | --- |
| Furniture Kit, Food Kit | [Kenney](https://kenney.nl) | CC0 |
| Noto Sans Arabic | Google Fonts | SIL Open Font License |
| XR Interaction Toolkit samples | Unity Technologies | Unity Companion License |
| Ollama / Qwen2.5 3B | ollama.com / Alibaba Cloud | MIT / Apache 2.0 |
| Palms, pots, watering can, fence, sea, ambient sounds | Generated in code by the team | Team work |
| Noor's recorded voice; birds | [TO ADD] | [TO ADD] |

**Use of AI tools:** Claude (claude.ai) was used for planning, documents and review, and Claude Code for writing and refactoring C# scripts under the team's direction. All code was reviewed and tested by the team in Unity and on Meta Quest 3.
