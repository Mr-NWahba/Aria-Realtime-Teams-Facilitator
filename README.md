# Aria: a realtime voice facilitator for Microsoft Teams meetings

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

> **Independent open-source project.** This is not a Microsoft product. It is not affiliated with, endorsed by, sponsored by or supported by Microsoft Corporation. See the [Disclaimer](#disclaimer).

Aria joins a Teams meeting as a participant, listens to the whole conversation, and answers **out loud** when someone says her name. She has her own **live video tile** showing her state, the meeting clock and the agenda timebox. She arrives with the **agenda read from the invite** and keeps time against it. Domain **skills** (for example construction, project delivery or agile) tell her what to listen for and what a good meeting must cover. She keeps notes, decisions, action items and a parking lot, looks up Microsoft 365 work data through **Work IQ**, and answers @mentions in the meeting chat. When the meeting ends she posts a recap and **emails attendees a summary, insights and an actions table**. Activity is exported as OpenTelemetry to **Microsoft Agent 365**.

> Status: working proof of concept. It runs end to end against a real tenant. See [Limitations](#limitations) before relying on it.

**AI teammate.** Aria is an Agent 365 AI teammate with her own Entra user account and mailbox. Invite her to a meeting like a colleague and she joins when it starts. Work IQ, mail and calendar run **as Aria**, not as a borrowed human account.

## Demo

**Aria's video tile: a clean, live intelligence HUD.** Rendered by the bot and streamed into the meeting at 15 fps, so everyone sees it without opening anything. A slim top bar carries presence, the meeting title, the active agenda timebox and clock. Beneath it, the **Skills** strip shows active specialist skills — starting lean at join and lighting up dynamically (`✦`) as the conversation shifts across domains — alongside live **Alignment** and **Voices** pills. Below that sit an **Agenda pacing** bar chart (showing how well the room is keeping to each item's timebox) and a live **Topic timeline** with timestamped milestones tracking every subject discussed. The main split gives primary room to **Live intelligence** (sourced **Work IQ** evidence from Microsoft 365, **Skill** insights, and **Risk** / **Alignment** alerts) beside a unified **Outcomes** column for **Decisions**, **Actions** and **Specialist tracking**. See [`docs/crisis-demo-script.md`](docs/crisis-demo-script.md) for a 4-minute crisis walkthrough where skills, milestones and Work IQ trigger automatically from conversation.

![Aria's live tile: slim top bar, four active crisis skills, Work IQ evidence cards and structured outcomes](docs/media/tile-live.png)

![Aria's facilitator tile: speaking, construction skills active, agenda item 2 of 4 with 1:30 left, a running timer, caption, and Decisions, Actions and Tracked cards](docs/media/tile-sample.png)

Ask for detail ("Aria, show us the actions") and the tile switches to a full list for 90 seconds, then returns to the overview. Decisions, tracked items, the parking lot and the agenda work the same way:

<img src="docs/media/tile-actions.png" alt="Breakdown view listing every action with owner and due date" width="480"> <img src="docs/media/tile-overrun.png" alt="Overview with an overrunning agenda item, meeting over time, and the external-guest banner" width="480">

**Live insights, knowledge and vision.** The **Live intelligence** panel shows what Aria has noticed — risks nobody owns, alignment gaps, and specialist skill alerts — alongside sourced **Work IQ** findings from your Microsoft 365 data. Ask for `"Aria, show the insights"` for the full-screen breakdown, or hold a sketch up to your webcam / share your screen and say `"Aria, capture this"`: the image and her analysis appear on the tile, any written actions or decisions join **Outcomes**, and the capture is embedded in the recap email.

<img src="docs/media/tile-insights.png" alt="Insights breakdown: Work IQ findings with citations and a Legal Compliance skill alert" width="480"> <img src="docs/media/tile-capture.png" alt="Capture view: an image with its title, summary and key points" width="480">

*Sample renders from the same code that streams into the call (sample data).*

**Early voice demo.**
[![Aria in a Teams meeting. Click to play the demo video with audio.](docs/media/aria-in-meeting.png)](docs/media/aria-demo.mp4)

*57-second unedited clip from a live Teams meeting (click the image to play, with audio). The bot's resource name is masked.*

What you hear (transcript of the clip):

> **Aria:** …capturing decisions, action items and summaries. What would you like me to do?
> **Host:** Morning all. This is our weekly sync for the Contoso rollout. Aria, can you keep notes for us today?
> **Aria:** Got it. I'll capture notes and keep track of decisions and action items as you go.
> **Host:** Aria, what meetings do we have coming up this week?
> **Aria:** I'll quickly check your calendar for the week, and then I'll summarise what's coming up.
> **Host:** Which of those look most important?

The clip shows the spoken introduction, answering when addressed by name, and the start of a Work IQ calendar lookup. The lookup's answer is not in this clip: that call timed out during this recording.

---

## Contents

- [Demo](#demo)
- [What it does](#what-it-does)
- [Skills: making Aria a specialist](#skills-making-aria-a-specialist)
- [How it compares](#how-it-compares)
- [Architecture](#architecture)
  - [Topology](#topology)
  - [Meeting lifecycle](#meeting-lifecycle)
  - [A spoken turn, end to end](#a-spoken-turn-end-to-end)
  - [Components](#components)
  - [Design decisions](#design-decisions)
- [Dependencies](#dependencies)
- [Identity and permissions](#identity-and-permissions)
- [Security model](#security-model)
- [Observability and audit](#observability-and-audit)
- [Deployment](#deployment)
- [Configuration reference](#configuration-reference)
- [Operating it](#operating-it)
- [Repository layout](#repository-layout)
- [Limitations](#limitations)
- [Contributing and security](#contributing-and-security)
- [Licence](#licence)
- [Disclaimer](#disclaimer)

---

## What it does

| Capability | How |
| --- | --- |
| **Speaks in the meeting** | Realtime speech-to-speech through Azure AI Voice Live (`gpt-realtime-2.1`), with server echo cancellation and noise suppression. Teams audio is 16 kHz PCM end to end, so nothing is resampled. |
| **Answers only when addressed** | Continuous transcription. A reply starts only when the agent's name is said as a whole word. The same speaker can ask a follow-up within 10 s without repeating the name. |
| **Knows who is talking** | Each utterance is attributed to the Teams dominant speaker. Attendee names feed the recogniser's phrase list. |
| **Meeting memory** | A text model folds the conversation into running notes every 15 s: summary, decisions, action items, open questions and an alignment score. Every reply carries a fresh briefing with who is speaking, time elapsed and remaining, and the notes. |
| **Live panel** | The tile and a companion browser dashboard show alignment, speaking share, a feed of skill, risk and Work IQ insights, and the notes, updating as people talk. Nobody has to @mention anything: Aria raises what matters on screen, not in the chat. |
| **Companion workspace (Copilot Managed Runtime + D-ID + GSAP)** | `apps/aria-console` is a React 19 + TypeScript + Tailwind v4 + GSAP (`Flip` + `quickSetter`) companion workspace built on the **Microsoft Copilot Managed Runtime SDK** (`@microsoft/cmr-apps`) and infused with the **D-ID Agents SDK** (`@d-id/client-sdk`). It pairs a calm Swiss Clinical Editorial overview (Warm Alabaster Paper & Deep Obsidian) with progressive unfolding: click any single-line insight to GSAP-`Flip` unfold verbatim M365 citations and a 3-node provenance trace, scrub clickable timeline milestones, inspect camera/whiteboard topology on the **Spatial Evidence Canvas**, stream a lip-synced **D-ID Humanoid Avatar** (`en-GB-AdaMultilingualNeural` paired with `en-GB-Ada:DragonHDLatestNeural`, with zero-cost 60fps GSAP Radial Voice Aura fallback), and open the **Executive FinOps Drawer** (*"What's the cost of this?"*) for live unit economics (`$0.018/min` core Voice+IQ) and an interactive 100-seat monthly TCO model. |
| **Facilitator tools** | `set_agenda`, `next_agenda_item`, `extend_agenda_item`, `park_topic`, `set_timer`, `record_action_item`, `record_decision`, `track_item`, `mark_covered`, `activate_skill`, `schedule_followup_meeting`, `show_on_screen`, `look_at`, `capture_visual`, `get_meeting_status`, `post_to_meeting_chat`, `post_recap_now`, `leave_meeting`, plus every Work IQ MCP tool. |
| **Video tile** | A rendered 1280×720 or 640×360 NV12 stream (whichever Teams asks for) replaces the default bot placeholder. It shows presence, clock, agenda timebox, timer, tallies, captions and the active specialisms. Frames are only rendered while someone is viewing. |
| **Agenda from the invite** | At join, Aria finds the meeting in the agent account's calendar, extracts the agenda and timeboxes from the invite text, and starts the first item. |
| **Live insights** | Each scribe pass can raise up to three insights (skill, risk, alignment, facilitation, pace), tagged by source and severity on the tile. When the conversation moves into another domain, Aria switches on the matching specialist skill on screen automatically. |
| **Live knowledge (Work IQ)** | When a fact from outside the meeting would help, Aria searches Microsoft 365 in the background via `workiq_retrieve` (~7 s semantic index search, falling back to `workiq_ask` if needed) and puts short, sourced cards in the feed. Switched off while an external guest is present. |
| **Vision** | `look_at` answers a question about the screen share or whatever the speaker holds up to their camera. `capture_visual` records it: title, summary, key points, plus any actions, decisions and tracked items written on it. The image is shown on the tile and embedded in the email. Frames are taken on demand only. |
| **Chat** | Every meeting-chat message goes into the notes, so actions typed in chat are picked up. Aria replies only when @mentioned. |
| **Work IQ** | Mail, calendar, files, chats and people lookups through the Work IQ MCP server, run as a delegated service account. |
| **AI teammate** | With `AgentIdentity` configured, Aria acts as her own Agent 365 agent user. Tokens come from the Entra Agent ID user flow (blueprint, agent identity, `user_fic`), with the host's managed identity as the blueprint credential, so the VM holds no secret for it. The service account remains as a fallback. |
| **Invite her like a colleague** | Aria polls her own calendar every minute and joins any Teams meeting she's invited to as it starts. Declining or removing her keeps her out. Links rewritten by Defender Safe Links are unwrapped. |
| **Meeting chat** | Posts a join notice and the recap through Bot Framework proactive messaging. Answers @mentions with the same tools and notes as the voice path. |
| **Time-keeping** | Keeps each agenda item to its timebox and, when one overruns, asks whether to move on, extend or park it. Gives a halfway check and a wrap-up warning that lists anything the active skills say hasn't been covered. |
| **External-guest policy** | When a guest, phone dial-in, anonymous user or other-tenant user joins, Aria announces it and **withdraws organisation-data tools**. The alternative policy setting makes her leave. |
| **End-of-meeting report** | Posts a recap to the chat and emails internal attendees a summary, key insights, decisions, actions (owner and due date), open questions, next steps and share of speaking time. |
| **Self-management** | Leaves when alone for 60 s, rebuilds the voice session if it drops (re-seeding it with the notes), and leaves if it cannot recover. |

## Skills: making Aria a specialist

One codebase, many specialists. Each deployment has a **profile** that sets Aria's purpose. Each meeting gets the **skills** that fit it, chosen automatically from the subject and agenda, or switched on by voice ("Aria, treat this as an incident review").

A skill is a `SKILL.md` file, in the same shape as Agent 365, Claude and VS Code skills:

```markdown
---
name: construction-project
description: Construction project and site meetings - progress, programme, design, commercial and safety
triggers: [construction, site, RFI, variation, NEC, JCT, snagging]
track: [RFIs, Variations and change, Early warnings, Health and safety, Programme and critical path]
checklist:
  - Health and safety first (incidents, near misses, RAMS)
  - Programme progress against baseline
  - Outstanding RFIs and design information
---
Guidance in plain English: run order, what to probe, what never to say...
```

| Field | What it drives |
| --- | --- |
| `triggers` | Selection. A text model matches the meeting's subject and agenda against each skill's description and triggers. Keyword matching is the fallback. |
| `track` | Categories Aria listens for and records with `track_item`, and that the scribe extracts from the transcript. Each becomes its own section in the recap and email. |
| `checklist` | What a good meeting of this kind covers. Items are ticked off live (`mark_covered`). Anything uncovered is raised in the wrap-up warning and listed in the recap as "Not covered this time". |
| body | Behaviour guidance appended to the voice and chat instructions, for example "open with safety" or "never state a contractual position as fact". |

**Built-in skills:** `construction-project`, `project-delivery` (RAID and governance), `agile-sprint`, `client-sales` (MEDDICC), `incident-review` (blameless post-incident review), `crisis-manager`, `ransomware-incident-response` (defensive response room), `strategy-consultant` and `legal-compliance`. The last four are ported from the Offline Neural Facilitator. Active skills feed the scribe their guidance, so it raises **Skill** insights specific to the discussion, not just generic notes.

**Customer skills** layer one organisation's or project's context on top of a domain skill: the people, the contract, key dates, and what matters most. [`samples/skills/riverside-phase2`](samples/skills/riverside-phase2/SKILL.md) is a fictional example for a housing scheme under an NEC4 contract. Drop it into the custom skills folder, and any meeting mentioning "Riverside" picks it up automatically; or say "Aria, use the Riverside skill".

**Profiles** (`profiles/<name>.md`) set the purpose and the skills that are always on for a deployment:

```markdown
---
name: construction-pm
purpose: Facilitator for a construction project team, supporting the project manager...
skills: [construction-project, project-delivery]
---
The project manager chairs; you keep time and the record...
```

Set `Facilitator:Profile` to choose one. Custom skills and profiles go in `Facilitator:CustomSkillsPath` (default `C:\rtbot\skills`), outside the app folder, so redeploys keep them. A custom skill with the same name replaces a built-in one. Files are read at each join, so edits apply from the next meeting with no restart.

## How it compares

As of November 2026:

| | Speaks in the meeting | Customisable | Org data | Teams |
| --- | --- | --- | --- | --- |
| **Aria (this repo)** | **Yes, by name, realtime** | Fully (code) | Work IQ (delegated) | Yes |
| Microsoft Facilitator | No (chat @mention) | No | Microsoft 365 Copilot | Yes, internal meetings only |
| Claude in meetings (announced) | No (chat) | Limited | Connectors | No (Google Meet first) |
| Zoom AI Companion live agent | Announced | Limited | Zoom | No |

---

## Architecture

### Topology

```mermaid
flowchart LR
    subgraph M365["Microsoft 365 tenant"]
        direction TB
        TM["Teams meeting<br/>participants"]
        CHAT["Meeting chat"]
        GRAPH["Microsoft Graph<br/>calls · onlineMeetings · installedApps<br/>users · sendMail"]
        WIQ["Work IQ MCP server<br/>(delegated)"]
        A365["Agent 365<br/>observability"]
        ENTRA["Microsoft Entra ID"]
    end

    subgraph BF["Azure Bot Service"]
        BOT["Azure Bot<br/>Teams channel + calling"]
        CONN["Bot Connector"]
    end

    subgraph AZ["Azure subscription"]
        direction TB
        subgraph VM["Windows Server VM (public FQDN, Let's Encrypt cert)"]
            direction TB
            SVC["RtBot Windows service<br/>ASP.NET Core · .NET 10"]
            MEDIA["Teams media platform<br/>(native, TCP 8445)"]
        end
        AIS["Azure AI Services / Foundry<br/>Voice Live: gpt-realtime-2.1 + azure-speech<br/>Chat: gpt-5.4-mini"]
        MI["User-assigned<br/>managed identity"]
        APPI["Application Insights<br/>(optional)"]
    end

    TM <== "RTP audio, 16 kHz PCM" ==> MEDIA
    MEDIA <--> SVC
    GRAPH -- "call notifications<br/>HTTPS 443 /api/calling" --> SVC
    SVC -- "join / leave / roster" --> GRAPH
    BOT -- "chat activities<br/>HTTPS 443 /api/messages" --> SVC
    SVC -- "proactive posts" --> CONN --> CHAT
    SVC <== "WebSocket, PCM both ways" ==> AIS
    SVC -- "chat completions" --> AIS
    SVC -- "MCP over HTTPS" --> WIQ
    SVC -- "recap email" --> GRAPH
    SVC -- "OTel (S2S)" --> A365
    SVC -. "OTel" .-> APPI
    SVC -. "tokens" .-> ENTRA
    MI -. "AI Services auth" .-> AIS
```

**Network surface on the VM**

| Port | Direction | Purpose |
| --- | --- | --- |
| 443/TCP | Inbound | HTTPS signalling: Graph call notifications, Bot Framework chat activities, operator API, and per-call companion dashboard. |
| 8445/TCP | Inbound | Teams real-time media (native media platform, mutual TLS). |
| 80/TCP | Inbound | Let's Encrypt HTTP-01 challenge only (win-acme renewals). |
| 3389/TCP | Inbound | RDP, restricted to `allowedManagementCidrs` (empty by default). |

### Meeting lifecycle

```mermaid
sequenceDiagram
    autonumber
    actor Op as Operator / user
    participant Bot as RtBot service
    participant G as Graph (calls)
    participant VL as Voice Live
    participant TX as Text model
    participant Ch as Meeting chat
    participant M as Exchange (mail)

    Op->>Bot: POST /api/meetings/join (join URL)  — or call Aria directly
    Bot->>G: join meeting (app-hosted media)
    G-->>Bot: call established, roster
    Bot->>G: look up subject + schedule (onlineMeetings)
    Bot->>VL: open session (instructions, tools, phrase list)
    Bot->>Ch: install app in chat, post join notice
    Bot->>VL: spoken introduction
    loop every 5 s
        Bot->>TX: every 15 s: fold new turns into notes
        Bot->>VL: time checks at 50% and T-5 min
        Note over Bot: roster change → external-guest policy<br/>alone for 60 s → leave
    end
    Op-->>Bot: meeting ends / everyone leaves
    Bot->>TX: final notes pass + report with insights
    Bot->>M: email report to internal attendees
    Bot->>Ch: post recap
```

### A spoken turn, end to end

```mermaid
sequenceDiagram
    autonumber
    participant P as Participant
    participant MP as Media platform
    participant CH as CallHandler
    participant BR as VoiceLiveBridge
    participant VL as Voice Live
    participant TS as MeetingToolset
    participant W as Work IQ

    P->>MP: "Aria, what did we agree with Contoso last week?"
    MP->>CH: 20 ms PCM frames (+ dominant speaker)
    CH->>BR: 100 ms chunks
    BR->>VL: input audio
    VL-->>BR: speech_started (item id)
    Note over BR: item id ↦ current dominant speaker
    VL-->>BR: transcription completed
    Note over BR: whole-word name match → addressed
    BR->>VL: response.create + briefing (speaker, clock, notes)
    VL-->>BR: function call: workiq_ask
    VL-->>P: interim "Let me look that up." (via pacer)
    BR->>TS: InvokeAsync (refused if meeting is restricted)
    TS->>W: MCP tools/call (delegated token)
    W-->>TS: result
    TS-->>BR: tool output
    BR->>VL: function output, response.create
    VL-->>BR: audio deltas
    BR->>CH: OutboundAudioPacer (one frame per 20 ms)
    CH->>MP: send
    MP-->>P: spoken answer
    Note over BR,VL: if a participant talks over Aria:<br/>flush → cancel → truncate to played duration
```

### Components

| Path | Responsibility |
| --- | --- |
| `src/RtBot/Program.cs` | Host, DI, Kestrel HTTPS (certificate resolved by FQDN so renewals don't break start-up), JWT schemes (Entra operator, Bot Framework), OpenTelemetry with Agent 365. |
| `Teams/TeamsCallingService.cs` | Graph Communications client, media session, join and answer calls, one `CallHandler` per call. |
| `Teams/CallHandler.cs` | One live call. Audio pump, dominant-speaker attribution, roster and external-guest policy, facilitator loop (scribe, time checks, leave when alone), wrap-up (recap and email). Implements `IMeetingActions`. |
| `Teams/MeetingDetailsLookup.cs` | Meeting subject and schedule from Graph `onlineMeetings`. |
| `Voice/VoiceLiveBridge.cs` | The Voice Live session. Configuration, reconnect with notes re-seeding, name and follow-up gating, per-response briefing, barge-in truncation, tool dispatch. |
| `Media/OutboundAudioPacer.cs` | Owns the playback clock: one 640-byte frame every 20 ms, three frames of lookahead, click-free flush, true played duration for truncation. |
| `Media/FacilitatorTileRenderer.cs` | Draws the video tile with GDI+ and converts it to NV12 (BT.601). |
| `Media/VideoTilePump.cs` | Streams the tile at 15 fps in the format Teams prefers, only while the video is being viewed. Sends the D-ID avatar's frames instead whenever they are fresh. |
| `Media/DidAvatarSession.cs` | Aria's D-ID face in a call: creates the Agents Streams V2 session, runs the avatar bridge, reconnects, falls back. |
| `Media/Nv12Scaler.cs` | Fits avatar frames of any size into the tile without distorting them. |
| `Voice/AvatarSpeechRouter.cs` | Sends each reply to the face sentence by sentence and holds Voice Live's audio as the fallback. |
| `avatar-bridge/aria_avatar_bridge.py` | Python helper that joins D-ID's LiveKit room and relays video, audio and speak/interrupt commands. |
| `Facilitator/MeetingAgendaLoader.cs` | Finds the meeting in the agent account's calendar and extracts the agenda and timeboxes from the invite. |
| `Facilitator/SkillLibrary.cs`, `MeetingSkill.cs` | Loads profiles and `SKILL.md` files (built-in and custom), selects skills per meeting, and renders them into instructions. |
| `Facilitator/MeetingContext.cs` | The meeting's durable state: transcript turns, participants and attendees, talk time, notes, briefing renderer. |
| `Facilitator/MeetingScribe.cs` | Rolling notes every 15 s (with alignment, skill insights and Work IQ questions), and the final report with insights. |
| `Facilitator/MeetingToolset.cs` | Local facilitator tools plus the MCP catalogue, with restricted-mode filtering **and** enforcement at dispatch. |
| `Facilitator/MeetingMailer.cs` | Resolves internal attendees and sends the HTML report through Graph `sendMail`. All content is HTML-encoded. |
| `Facilitator/TextModelClient.cs` | Minimal Azure OpenAI v1 chat-completions client (JSON mode, tool loop, vision) on the managed identity. |
| `Chat/BotChatClient.cs` | Bot Connector proactive messages and replies. Installs the Teams app into the meeting chat with resource-specific consent. Allow-lists Bot Connector hosts. |
| `Controllers/MessagesController.cs` | `POST /api/messages`: chat @mentions answered by the text model with the meeting's tools. |
| `Controllers/MeetingsController.cs` | Operator API: join, leave, say, list. |
| `Controllers/PlatformCallController.cs` | Graph calling webhook. The SDK validates Graph's token on every notification. |
| `Tools/ToolCatalog.cs` | MCP client connections (Work IQ and any extras) and tool-call spans. |
| `Controllers/LiveController.cs`, `LivePage.cs` | The companion dashboard: a static page plus a key-protected JSON state endpoint per live call. |
| `Tools/DelegatedTokenProvider.cs` | Redeems the service account's refresh token for Work IQ and Graph scopes and persists rotations. |
| `Tools/AgentUserTokenProvider.cs` | Acquires tokens as the Agent 365 AI teammate (Entra Agent ID user flow, managed identity as the blueprint credential), falling back to the service account. |
| `Teams/CalendarAutoJoinService.cs` | Polls Aria's own calendar and joins Teams meetings she is invited to as they start. |
| `Observability/AgentTelemetry.cs` | Agent 365 / OpenTelemetry span helpers. |

### Design decisions

The full decision record is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). In short:

1. **An application-hosted media bot, not a meeting extension.** It is the only Teams path that gives a bot raw, real-time call audio both ways. Microsoft supports it but discourages it for AI agents, and it requires a Windows VM.
2. **Voice Live, not the raw Realtime API.** Native 16 kHz PCM matches Teams, it has server-side echo cancellation (the agent hears itself in the meeting mix), noise suppression, semantic VAD, interim responses, and managed-identity auth.
3. **Gated responses.** `CreateResponse = false` on the VAD. An always-on responder talks over everyone in a group call.
4. **Per-response briefing, not a growing prompt.** `StartResponseAsync(additionalInstructions)` attaches the current state to each reply without adding it to the model's context window.
5. **Two models.** The realtime model is for conversation. A cheaper text model (`gpt-5.4-mini`) handles notes, the report and chat answers, where structured JSON output and long context matter more than latency.
6. **Local MCP dispatch.** Tool calls run in this process, so restricted-mode enforcement, telemetry and per-call auth stay in the agent's control.
7. **Bot Framework for chat.** App-only Graph `POST /chats/{id}/messages` is reserved for migration and returns Forbidden. Proactive Bot Connector messages are the supported path.

---

## Dependencies

### Runtime and NuGet

| Package | Version | Why |
| --- | --- | --- |
| .NET / ASP.NET Core | 10.0 (LTS) | Host. Target `net10.0-windows`, x64 only. |
| `Microsoft.Graph.Communications.Calls.Media` | 1.2.0.18742 | Teams calling and real-time media. **Must be kept current**: versions older than about 3 months stop working against the service. |
| `Microsoft.Skype.Bots.Media` | 1.33.0.258-preview | Native media platform (direct reference required for native assets). |
| `Azure.AI.VoiceLive` | 1.2.1 | Realtime voice session. |
| `Azure.Core` | 1.65.0 | Credentials (includes the former Azure.Identity types). |
| `ModelContextProtocol.Core` | 2.4.0 | MCP client for Work IQ. |
| `Microsoft.Identity.Client` | 4.92.0 | App-only tokens (Graph, Bot Connector, Agent 365). |
| `Microsoft.OpenTelemetry` | 1.2.0 | OpenTelemetry distro with the Agent 365 exporter. |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | 10.0.0 | Operator API and Bot Framework token validation. |
| `Microsoft.Extensions.Hosting.WindowsServices` | 10.0.0 | Runs as a Windows service. |
| `System.Security.Cryptography.ProtectedData` | 10.0.0 | DPAPI-encrypted secrets at rest. |
| `Azure.Security.KeyVault.Secrets` | 4.8.0 | Optional token store when a private-endpoint Key Vault is available. |

### Azure

| Service | Notes |
| --- | --- |
| Windows Server VM | `Standard_D4s_v5` or larger. Public IP with DNS label, inbound 443 and 8445. Visual C++ runtime, .NET 10 SDK and ASP.NET Core runtime. |
| Azure AI Services (Foundry) | Voice Live in a region with realtime models (built in Sweden Central). `gpt-realtime-2.1` is service-managed in Voice Live. Deploy a chat model for the scribe (default deployment name `gpt-5.4-mini`). |
| Azure Bot | Teams channel with **calling enabled**. Calling webhook `https://<fqdn>/api/calling`, messaging endpoint `https://<fqdn>/api/messages`. Single-tenant. |
| User-assigned managed identity | `Cognitive Services User` on the AI Services resource. |
| Log Analytics and Application Insights | Optional second telemetry sink. |
| Key Vault | Optional. Used only when reachable over a private endpoint. Otherwise secrets are DPAPI-encrypted on the VM. |

### Microsoft 365

| Item | Notes |
| --- | --- |
| Teams app | Built from [`teams-app/manifest.json`](teams-app/manifest.json) (replace `{{BOT_APP_ID}}` and `{{BOT_HOST}}`), uploaded to the org catalogue. |
| Resource account (optional) | Teams resource account with a `PHONESYSTEM_VIRTUALUSER` licence, so users can call or add the agent from Teams. |
| Work IQ service account | A licensed user the agent acts as for Work IQ and for sending the recap email. |
| Agent 365 AI teammate (recommended) | Blueprint, agent identity and agent user created with the Agent 365 CLI (`a365 setup all --aiteammate --m365`). The agent user needs an Agent 365 licence and a mailbox. Replaces the service account. |
| Work IQ | Generally available. Delegated only. Write actions are blocked unless an admin enables them. |
| Agent 365 | For observability export. |
| Teams application access policy | Lets the bot read `onlineMeetings` (subject and schedule) app-only. |

---

## Identity and permissions

**Bot app registration (application permissions, admin-consented)**

| Permission | Used for |
| --- | --- |
| `Calls.JoinGroupCall.All`, `Calls.JoinGroupCallAsGuest.All`, `Calls.AccessMedia.All` | Join meetings and access call audio. |
| `OnlineMeetings.Read.All` | Meeting subject and schedule (also needs the Teams application access policy). |
| `TeamsAppInstallation.ReadWriteAndConsentSelfForChat.All` | Install itself into a meeting chat, granting its RSC permissions, so it can post and be @mentioned. |
| `Agent365.Observability.OtelWrite` | Export telemetry to Agent 365 (service-to-service). |

**Delegated grants for the AI teammate** (client = agent identity, principal = agent user, consent type `Principal`)

| Resource | Scopes | Used for |
| --- | --- | --- |
| Microsoft Graph | `Mail.ReadWrite`, `Mail.Send`, `Calendars.ReadWrite`, `OnlineMeetings.ReadWrite`, `User.ReadBasic.All` | Recap email from Aria's mailbox, reading invites (agenda and auto-join), resolving attendees. |
| Work IQ | `WorkIQAgent.Ask` | Work IQ MCP as Aria. |

The blueprint also needs a federated identity credential trusting the media host's managed identity (issuer `https://login.microsoftonline.com/<tenant>/v2.0`, subject = managed identity principal id, audience `api://AzureADTokenExchange`).

**Delegated grants for the fallback service account** (consent type `Principal`, not tenant-wide)

| Scope | Used for |
| --- | --- |
| `WorkIQAgent.Ask` | Work IQ MCP. |
| `Mail.Send` | Recap email, sent from the service account. |
| `User.ReadBasic.All` | Resolve attendees to email addresses. |
| `Calendars.Read` | Read the meeting invite to pick up the agenda. |
| `Calendars.ReadWrite` | Optional. For creating test meetings, and later for booking follow-ups. |

**Teams app RSC permissions:** `Calls.JoinGroupCalls.Chat`, `Calls.AccessMedia.Chat`, `OnlineMeetingParticipant.Read.Chat`, `ChatMessage.Read.Chat`, `ChatMessage.Send.Chat`.

**Operator API:** the app exposes app role `RtBot.Operate` and delegated scope `Meetings.Join`. Pre-authorise the Azure CLI client so operators can call it with `az login`.

---

## Security model

| Concern | Control |
| --- | --- |
| Public endpoints | Every route needs a token. `/api/calling` is validated by the Graph Communications SDK, `/api/messages` by a Bot Framework JWT scheme (issuer `https://api.botframework.com`, audience = app id, keys from Bot Framework OpenID metadata), and the operator API by Entra JWT plus the `RtBot.Operate` role or `Meetings.Join` scope. Only `/api/health` and the static `/live/{callId}` shell are anonymous; `/api/live/{callId}` requires the unguessable per-call `X-Live-Key` header. |
| Token exfiltration via `serviceUrl` | Chat replies go only to `*.botframework.com` and `*.trafficmanager.net` hosts. |
| Secrets at rest | No secrets in the repo or in configuration files. The client secret and the Work IQ refresh token are DPAPI-encrypted with the **machine** key on the VM (unreadable if copied off it). AI Services uses the managed identity. |
| External participants | When anyone not provably internal is present, organisation-data tools are removed from the model's tool list **and** refused at dispatch, for both voice and chat. The model's instructions are not the security boundary. Policy options are `Restrict` (default), `Leave` or `Allow`. |
| Email distribution | The report goes only to attendees in the agent's own tenant, plus the organiser. External attendees are never emailed. Every value is HTML-encoded. |
| Prompt injection | Organisation-data tools act as Aria's agent user (or the fallback service account), so they can never see more than she can: only what has been shared with her. Work IQ write actions stay disabled unless an admin enables them. |
| Disclosure | Aria announces herself by voice and in chat on joining, says she is taking notes, and accepts requests to leave. |
| Least privilege on mail | `Mail.Send` and `User.ReadBasic.All` are granted to the service account only. |
| Certificates | Let's Encrypt via win-acme with automatic renewal. The service picks up the current certificate for the FQDN at start-up. |

> **Media Access API terms.** Graph's `updateRecordingStatus` is only allowed for compliance-recording bots, so this agent does not set the recording indicator. Its spoken and written join notice is the disclosure, and the recap is produced only after that notice has been given. Review this against your own compliance requirements before production use.

---

## Observability and audit

| Signal | Where |
| --- | --- |
| Meeting span (one per call) | Agent 365 (and Application Insights if configured). |
| Tool-call spans (Work IQ and other MCP tools) | Agent 365. |
| Work IQ requests | Microsoft Purview audit, as Aria's agent user. |
| Recap emails | Aria's Sent Items and the Exchange audit log. |
| Graph and token activity | Entra sign-in logs for the bot's service principal. |
| Service log | Windows Application event log (warnings and errors). |

**Not yet emitted:** per-turn inference spans for voice replies, chat answers and scribe/report calls, and spans for local tools and email. The agent reports under its app registration id rather than an Entra Agent ID, so it appears in Agent 365 as telemetry but not as a registry-managed agent.

---

## Deployment

### 1. Azure infrastructure

```powershell
az deployment group create -g <rg> -f infra/main.bicep `
  -p dnsLabel=<label> adminUsername=<user> adminPassword=<password> operatorObjectId=<your-object-id>
```

The template creates the VM, NSG, public IP, managed identity, AI Services, Log Analytics, Application Insights and Key Vault, and assigns the roles. It deploys a realtime model and a transcription model. The current code uses the service-managed `gpt-realtime-2.1` in Voice Live, so those two deployments are optional. **Add a chat model deployment** for the scribe (for example `gpt-5.4-mini`).

### 2. Entra and Bot

1. Register a single-tenant app. Add the application permissions above and grant admin consent.
2. Expose the `RtBot.Operate` app role and `Meetings.Join` scope, and pre-authorise the Azure CLI.
3. Create an **Azure Bot** with that app id. Enable the Teams channel with **calling**. Set the calling webhook to `https://<fqdn>/api/calling` and the messaging endpoint to `https://<fqdn>/api/messages`.
4. Grant `Agent365.Observability.OtelWrite` to the app for Agent 365 export.

### 3. Teams

```powershell
# Teams application access policy so the bot can read online meeting details
New-CsApplicationAccessPolicy -Identity RtBot-Meetings -AppIds <bot-app-id>
Grant-CsApplicationAccessPolicy -PolicyName RtBot-Meetings -Global
```

Fill in `teams-app/manifest.json`, zip it with the two icons, and upload it to the org app catalogue. Optionally create a resource account and associate it with the bot so people can call the agent directly.

### 4. Media host

Run [`scripts/Initialize-MediaHost.ps1`](scripts/Initialize-MediaHost.ps1) on the VM. It installs the runtime prerequisites and gets a Let's Encrypt certificate for the FQDN. Then install the service from [`scripts/install-service.template.ps1`](scripts/install-service.template.ps1). Configuration is machine environment variables of the form `RtBot__Section__Key`.

### 5. Work IQ and mail service account

```powershell
Copy-Item scripts/deployment.example.ps1 scripts/deployment.local.ps1   # git-ignored; fill in
./scripts/Reconnect-WorkIq.ps1   # device-code sign-in; token stored encrypted on the VM
```

Grant the delegated scopes (`WorkIQAgent.Ask`, `Mail.Send`, `User.ReadBasic.All`) to the service account.

### 5b. AI teammate (recommended)

```powershell
a365 setup all --agent-name "Aria" --aiteammate --m365 --messaging-endpoint https://<fqdn>/api/messages
a365 publish --aiteammate          # then upload manifest.zip in the Microsoft 365 admin center
```

Create an instance from the admin center or Teams, which creates the agent user with a licence and mailbox. Then:

1. Grant the agent identity the delegated scopes in the table above, with the agent user as principal.
2. Add a federated identity credential on the blueprint for the media host's managed identity.
3. Set `RtBot__AgentIdentity__Enabled=true`, `BlueprintId`, `AgentIdentityId`, `AgentUserId` and `AgentUserUpn` as machine environment variables, and restart.

The start-up log shows `Acting as AI teammate <upn>` for each resource once the flow works.

### 6. Build and deploy

```powershell
./scripts/Publish-ToHost.ps1   # pushes source, builds on the VM, restarts the service
```

---

## Configuration reference

All settings are under `RtBot` in [`appsettings.json`](src/RtBot/appsettings.json), overridable with environment variables such as `RtBot__Voice__Model`.

| Key | Default | Meaning |
| --- | --- | --- |
| `AzureAd:TenantId`, `AzureAd:AppId` | | Bot registration. |
| `AzureAd:AppSecretFile` | `C:\rtbot\state\client.secret` | DPAPI-protected client secret. |
| `Media:ServiceFqdn` | | Public FQDN. Must match the certificate. |
| `Media:CertificateThumbprint` | | Optional. Falls back to the newest valid certificate for the FQDN. |
| `Voice:Endpoint` | | AI Services endpoint. |
| `Voice:Model` | `gpt-realtime-2.1` | Voice Live model. |
| `Voice:TranscriptionModel` | `azure-speech` | Supports a phrase list, which matters for name recognition. |
| `Voice:VoiceName` | `en-GB-Ada:DragonHDLatestNeural` | Azure Speech DragonHD voice. |
| `Voice:AgentName` / `NameAliases` | `Aria` | Name the agent answers to, plus recogniser misspellings. |
| `Voice:FollowUpWindowSeconds` | `10` | Follow-ups without the name. |
| `Tools:WorkIqMcpUrl` | Work IQ endpoint | MCP server. |
| `Tools:TeamsAppCatalogId` | | Catalogue id installed into each meeting chat. |
| `Facilitator:ExternalParticipants` | `Restrict` | `Allow`, `Restrict` or `Leave`. |
| `Facilitator:ScribeModel` | `gpt-5.4-mini` | Chat deployment for notes, report and chat answers. |
| `Facilitator:ScribeIntervalSeconds` | `15` | Notes cadence. |
| `Facilitator:WrapUpWarningMinutes` | `5` | End-of-meeting warning. |
| `Facilitator:PostRecapOnEnd` | `true` | Chat recap. |
| `Facilitator:EmailRecapOnEnd` | `true` | Email report to internal attendees. |
| `Facilitator:MinTurnsForEmail` | `3` | Skip email for empty or test calls. |
| `Facilitator:LeaveWhenAloneSeconds` | `60` | Auto-leave once attendees have arrived and subsequently left. |
| `Facilitator:WaitForFirstAttendeeMinutes` | `15` | Pre-arrival grace window when Aria joins an empty meeting room early. |
| `Facilitator:Profile` | `default` | Instance profile (`profiles/<name>.md`). Plain name only. |
| `Facilitator:CustomSkillsPath` | `C:\rtbot\skills` | Custom skills and profiles; overrides built-ins by name. |
| `Avatar:ApiKeyFile` | `C:\rtbot\state\did.secret` | DPAPI-encrypted D-ID Basic API key used to mint 1-hour domain-scoped client keys. |
| `Avatar:VoiceId` | `en-GB-AdaMultilingualNeural` | Azure neural voice matched to Aria's Ada HD call persona for D-ID WebRTC video. |
| `Avatar:CompanionAppUrl` | | Optional Copilot Managed Runtime App Player URL (`https://play.managedapps.cloud.microsoft/apps/<appId>`). |
| `Avatar:AgentId` | | D-ID agent (`agt_...`). Empty uses the one the companion console created, saved as `did-agent.id` beside the key. Must be an **Expressive** agent for the Teams tile. |
| `Avatar:TeamsTile` | `true` | Show the D-ID avatar as Aria's video tile in Teams, speaking her replies. Off, or no key, keeps the rendered facilitator tile. |
| `Avatar:PythonPath` | `python` | Python 3.9+ on the host with the `livekit` package (`scripts/Install-AvatarBridge.ps1`). |
| `Avatar:BridgeScript` | | Path to `aria_avatar_bridge.py`. Empty uses the copy published beside the bot (`avatar-bridge\`). |
| `Avatar:TeamsSpeakTimeoutSeconds` | `8` | If the avatar has not started speaking this long after a reply is handed over, Aria falls back to Voice Live's voice and the rendered tile. |
| `Avatar:TeamsMaxRestarts` | `3` | Reconnect attempts per call (after 5, 15 and 45 s) before the rendered tile stays for the rest of the call. |
| `Observability:EnableAgent365` | `false` | Agent 365 export. |
| `Observability:ApplicationInsightsConnectionString` | | Optional second sink. |

---

## Copilot Managed Runtime & D-ID Humanoid Avatar (`apps/aria-console`)

The companion experience in [`apps/aria-console`](apps/aria-console) runs both inside **Microsoft Copilot Managed Runtime (CMR)** (`@microsoft/cmr-apps` + `@microsoft/cmr-apps-vite-plugin`) and directly on the media host at `/live/<callId>`.

```powershell
# 1. Local development in Vite or Copilot Managed Runtime App Player
cd apps/aria-console
npm install
npm run dev

# 2. Onboard & run in the Copilot Managed Runtime App Player (requires tenant sign-in)
npm install -g @microsoft/cmr-cli@latest
ms auth login
ms app init --display-name "Aria Executive Companion" --repo none
ms app dev

# 3. Optional: encrypt your D-ID API key into Windows DPAPI on vm-rtbot (never stored in git or browser bundles)
cd ../..
./scripts/Set-DidAvatarKey.ps1
```

When no D-ID key is present, `PresenceStage` runs the zero-cost **60fps GSAP SVG Radial Voice Aura** automatically. When `did.secret` is configured on the host, `POST /api/avatar/session` mints a short-lived (`3600 s`), origin-locked D-ID `client_key` (never exposing your Basic API key to the browser) and streams lip-synced WebRTC video in `en-GB-AdaMultilingualNeural`.

### Aria's D-ID face on the Teams tile

With the same key on the host, Aria's video tile in the meeting itself becomes her lip-synced D-ID avatar, speaking her replies, instead of the rendered facilitator dashboard.

```powershell
./scripts/Set-DidAvatarKey.ps1          # once: the D-ID key, DPAPI-encrypted on the host
./scripts/Publish-ToHost.ps1            # ships the bot and src/RtBot/avatar-bridge
./scripts/Install-AvatarBridge.ps1      # once: checks Python 3.9+ on the VM, installs livekit
```

How it works, per call:

1. `DidAvatarSession` creates a D-ID **Agents Streams V2** session (`POST /v2/agents/{id}/sessions`) on the host. The Basic key never leaves the bot process.
2. It starts `avatar-bridge/aria_avatar_bridge.py` and hands it only the session's short-lived LiveKit URL and token, over stdin. The helper joins the room and returns NV12 video and 16 kHz PCM over stdout.
3. `VideoTilePump` sends the avatar frames, fitted to 1280x720 or 640x360 on the avatar's own background, whenever they are fresh. Any gap shows the rendered tile again, frame by frame.
4. `AvatarSpeechRouter` hands Voice Live's reply transcript to D-ID sentence by sentence (`did.speak`), so the first sentence starts while the rest is still being written. D-ID speaks it in `Avatar:VoiceId` with matching lips, and that audio goes to the meeting through the same 20 ms pacer. Voice Live's own audio is held back, not played.
5. Barge-in still works: speech from the room sends `did.interrupt`, flushes the pacer and truncates the model's turn as before.

Fallback is automatic. No key, no Expressive agent, no Python, or a helper that fails to connect means the rendered tile and Voice Live's voice, exactly as without the avatar. If the avatar fails before it has said anything of a reply, the held Voice Live audio plays instead, so no answer is lost. `GET /api/avatar/status?callId=<id>` reports `teamsTile` as `off`, `starting`, `live` or `fallback`.

Trade-offs to know:

- **Voice.** Aria sounds like `en-GB-AdaMultilingualNeural` (D-ID's Microsoft voice), not the DragonHD voice, while the avatar is live.
- **Delay.** D-ID has to render each sentence before she starts, which adds roughly one to two seconds to the start of each reply.
- **Cost.** D-ID bills streaming by the minute (about $0.35 to $0.45 a minute on its API plans at the time of writing, check your plan). The session stays open for the whole call. D-ID does not document whether connected but silent time is billed.
- **Voice Live still produces audio** for each reply (held as the fallback), so its cost does not change.

First live test (not yet exercised against D-ID or a real meeting):

- The agent behind `did-agent.id` (or `Avatar:AgentId`) must be **Expressive**. The console falls back to creating a Clip agent on plans without Expressive avatars, and a Clip agent cannot stream through LiveKit, so the tile stays rendered and the log says so.
- Ask Aria a two- or three-sentence question. All sentences should be spoken. If only the first is, D-ID's `stream-video/done` events are not arriving as data packets and the helper's queue needs adjusting.
- Talk over her mid-answer. She should stop within a fraction of a second, mouth included.
- Stop the helper (end `python.exe` on the VM) mid-call. The tile should return to the dashboard and her voice to DragonHD within about ten seconds, and the avatar should come back after the restart delay.

---

## Operating it

```powershell
./scripts/Invite-Aria.ps1 -JoinUrl "<teams join url>"    # bring Aria into a meeting
./scripts/Invite-Aria.ps1 -List                           # active calls
./scripts/Invite-Aria.ps1 -Say "Summarise so far" -CallId <id>
./scripts/Invite-Aria.ps1 -Leave <id>
./scripts/Invite-Aria.ps1 -Status                         # model, tools, active calls
./scripts/Invite-Aria.ps1 -EnsureOnline                   # start the VM if it is deallocated
```

In a meeting:

- *"Aria, what meetings do I have with Contoso this week?"* (Work IQ)
- *"Aria, note that Sam will send the deck by Friday."* (action item)
- *"Aria, schedule a 25-minute follow-up with this group tomorrow at 10am."* (Graph calendar + Teams link)
- *"Aria, how long have we got?"*
- *"Aria, set a five-minute timer."*
- *"Aria, our agenda is status for ten minutes, budget for five, then risks."*
- *"Aria, let's move on."* / *"Aria, give us two more minutes."* / *"Aria, park that."*
- *"Aria, log an RFI: Sam needs the revised steel details by Thursday."* (with the construction skill)
- *"Aria, what haven't we covered?"*
- *"Aria, show us the actions."* / *"...the decisions"* / *"...the agenda"* / *"...the insights"* / *"Aria, back to the overview."*
- *"Aria, capture this."* (holding a sketch up to the camera, or sharing your screen)
- *"Aria, what does this slide say about the budget?"*
- `@Aria` in the meeting chat for a written answer.

---

## Repository layout

```
apps/aria-console/         Copilot Managed Runtime + D-ID + GSAP companion workspace
src/RtBot/                 the real-time Teams calling & media service
  Chat/                    Bot Connector client
  Configuration/           options, DPAPI secret file
  Controllers/             calling webhook, chat messages, live companion & D-ID session API
  Facilitator/             meeting context, scribe, scheduler, tools, mailer, text model client
  Media/                   audio pacing, NV12 video tile renderer and buffers
  Observability/           Agent 365 / OpenTelemetry helpers
  Teams/                   calling service, call handler, meeting lookup, join URL parser
  Tools/                   MCP catalogue, delegated tokens, token stores
  Voice/                   Voice Live bridge
  skills/                  built-in SKILL.md files and profiles/
tools/RtBot.Verify/        CLI checks for Voice Live, transcription pairings and Work IQ
infra/main.bicep           Azure infrastructure
scripts/                   host setup, deploy, Work IQ sign-in, D-ID key encryption, avatar bridge install, operator CLI
teams-app/                 Teams app manifest template and icons
docs/ARCHITECTURE.md       decision record and audio-path detail
```

---

## Roadmap

- **Copilot Managed Runtime Code Agents (`aka.ms/cmrcodeagents-signup`).** Today, GA **CMR Managed Apps** hosts Aria's executive companion UI (`apps/aria-console`) with zero Azure App Service cost, while the Windows media host handles stateful `Microsoft.Skype.Bots.Media` RTP audio/video sockets (`TCP 8445`). Once **CMR Code Agents** exits gated preview, stateless companion agents — pre-meeting briefing packs, post-meeting action chasers, and asynchronous Teams/M365 Copilot chat queries — can move onto CMR Code Agents alongside the Managed App, leaving the Windows VM exclusively for live call RTP media.
- **Per-turn OpenTelemetry GenAI spans.** Enrich Agent 365 exports with token-level cost attribution per spoken turn and Work IQ retrieval.

---

## Limitations

- **Windows VM required.** The Teams real-time media SDK is Windows x64 only and needs a public IP or a NAT per instance. A call is pinned to the VM that joined it.
- **Microsoft discourages this media path for AI agents.** Track Microsoft's guidance before production use.
- **No recording indicator** (see the security model). Disclosure is the join notice.
- **Vision is on demand.** Aria sees only the single frame taken when someone asks her to look or capture; she does not watch video continuously. A camera capture needs the speaker's camera to be on.
- **Speaker attribution uses the dominant speaker.** It can misattribute when people talk over each other.
- **Internal or external classification** relies on the tenant id Teams reports for each participant. Anyone it can't prove is internal is treated as external.
- **Voice Live sessions last about 60 minutes.** The bridge reconnects and re-seeds the notes, but the model's verbatim memory before the reconnect is lost.
- **Work IQ write actions** are disabled unless an admin enables them.
- **Agent 365:** per-turn inference spans and an Entra Agent ID are not done yet (see [Observability](#observability-and-audit)).

## Contributing and security

Issues and pull requests are welcome. Please don't include tenant ids, hostnames, tokens or meeting links in issues or commits. Keep your deployment values in the git-ignored `scripts/deployment.local.ps1`.

To report a security vulnerability, use GitHub's **private vulnerability reporting** (Security tab, then *Report a vulnerability*) rather than a public issue.

## Licence

Released under the [MIT License](LICENSE).

## Disclaimer

This is an independent, community open-source project.

- **Not a Microsoft product.** It is not affiliated with, endorsed by, sponsored by or supported by Microsoft Corporation or its subsidiaries. It is not Microsoft Facilitator or any other Microsoft offering, and Microsoft provides no support for it.
- **Trademarks.** Microsoft, Microsoft Teams, Microsoft 365, Microsoft Graph, Azure, Azure AI Foundry, Microsoft Entra, Work IQ, Agent 365, Exchange and Purview are trademarks of the Microsoft group of companies. Other names may be trademarks of their respective owners. They are used here only to describe what the software works with, and their use implies no endorsement.
- **No warranty.** The software is provided "as is", without warranty of any kind (see [LICENSE](LICENSE)). It is a proof of concept, not a production-hardened service.
- **Your responsibility.** Anyone who deploys it is responsible for:
  - complying with the terms of every service it uses, including the Microsoft Graph and Teams calling and media terms, the Azure OpenAI and Voice Live terms, and the Work IQ terms
  - meeting the recording, transcription, consent and notification laws and policies that apply to their meetings and participants
  - data protection, retention and the handling of meeting content
  - the Azure and Microsoft 365 costs it incurs
- **AI output.** Spoken answers, notes, insights and recap emails are generated by AI and may be inaccurate or incomplete. Check them before acting on them.
- **"Aria"** is this project's default agent name and is configurable. It does not refer to any product or service.
