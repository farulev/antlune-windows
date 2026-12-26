# Antlune for Windows

Native C# / .NET Framework WPF desktop application for artificial life and whole-brain biological connectome simulations (no Electron).

Created by **Rodion Farulev (FARULEV)** - [farulev.com](https://farulev.com)

> **Whole-Brain Connectome Modules**: Full Python/WebGL source code and connectome data for **FlyMind 3D** (*Drosophila* FlyWire v783) and **WormMind 3D** (*C. elegans* OpenWorm `c302`) live in the companion repository **[farulev/antlune-flymind](https://github.com/farulev/antlune-flymind)**.

---

## Screenshots

| Unified Organisms Hub (9 Worlds & Connectomes) | Embodied Organism Chat (+ Menu) |
|---|---|
| ![Unified Organisms Hub](docs/screenshots/01_organisms_unified.png) | ![Embodied Fly Chat](docs/screenshots/03_embodied_fly_chat.png) |

| FlyMind 3D (*Drosophila* FlyWire v783) | WormMind 3D (*C. elegans* OpenWorm c302) |
|---|---|
| ![FlyMind 3D](docs/screenshots/fly_v3_walk_side.png) | ![WormMind 3D](docs/screenshots/wormmind_overview.png) |

![Antlune Original C++/JAX Artificial Life Engines](docs/screenshots/organism_original_live.png)

---

## What's Inside

### 1. Unified "Organisms" Hub (`OrganismsHubView.cs`)
Top-level navigation is streamlined into **Antlune** | **Organisms** | **Settings**. Inside the **Organisms** tab, switch between all 9 live worlds and connectome simulations with **automatic background pausing** of inactive engines:
1. **Unified World** (`AntluneOrganism.py`)
2. **Active Inference Agents** (`pymdp 1.0.5`)
3. **FlowLenia** (original JAX engine)
4. **Particle Life**
5. **Neural Cellular Automata (Neural CA)**
6. **Avida** (original C++ `Avida 2.14.0`)
7. **Aevol** (original C++ `Aevol 9.4.0`)
8. **Drosophila (FlyMind 3D)** - 138,639-neuron FlyWire v783 connectome + NeuroMechFly v2 biomechanics (`FlyMindTabView.cs`)
9. **C. elegans (WormMind 3D)** - 302-neuron OpenWorm `c302` connectome + agar RFT locomotion (`WormMindTabView.cs`)

### 2. Embodied Organism Chat (`EmbodiedChatView.cs`, `embodied_brain_chat.py`)
- Launch direct conversations with the running **Drosophila** or **C. elegans** simulation from the `+` menu on the main Antlune screen.
- Streams real-time connectome telemetry (active behavior, neuron firing rates, energy, hunger, dopamine, octopamine, serotonin) into the model context.
- Records every dialogue and physiological response into episodic memory and a structured LoRA dataset, with a one-click consolidation button in the chat header for local Ollama models.

### 3. Next Research Milestone
Moving from episodic RAG and telemetry conditioning to **weight-level online LoRA adaptation** driven directly by neuromodulatory reward/pain signals (dopamine, octopamine, serotonin, physiological stress) from whole-brain connectome simulations. See [farulev/antlune-flymind](https://github.com/farulev/antlune-flymind) for details.

### 4. Artificial-Life Laboratory (`AntluneLab.py`, `LabView.cs`)
- Dedicated laboratory engine on `127.0.0.1:18479` for controlled Flow-Lenia / Lenia / multi-species experiments with scheduled interventions (feed, toxin, mutation, shock), multi-run comparison, CSV/JSON/PNG export, and native WPF 3D terrain view.

---

## Build & Run

Requirements: Windows 10/11 x64, .NET Framework 4.x, Python 3.11+ (`numpy`, `scipy`, `Pillow`), and optional local Ollama for embodied chat.

```powershell
.uild.ps1
.Terhon.Native.exe
```

## Author & License
Created by **Rodion Farulev (FARULEV)** - [farulev.com](https://farulev.com).
