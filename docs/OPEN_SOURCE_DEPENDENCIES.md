# Open source and free: license and dependency inventory

NILCE Professional is released under the **MIT License** (see `LICENSE`): free to use, copy, modify and redistribute, including commercially. There is no subscription, no account requirement, no advertising and no bundled third-party offers.

## What ships inside the installer

| Component | License | Notes |
|---|---|---|
| .NET 8 runtime (self-contained, Microsoft) | MIT | Included so users install nothing else |
| WPF (part of .NET) | MIT | |
| System.Management, System.Diagnostics.PerformanceCounter, System.Diagnostics.EventLog, System.ServiceProcess.ServiceController, System.Drawing.Common | MIT | Microsoft NuGet packages |
| NILCE source code and artwork (circuit-N logo, installer art) | MIT | Original work; no Norton code or assets |

## Used only to build and test (not shipped)

| Tool | License | Notes |
|---|---|---|
| Inno Setup 6 (installer compiler) | Inno Setup License: free for personal and commercial use, source available, **not an OSI-approved license** | The produced `NILCE_Professional_Setup.exe` contains no Inno Setup code that restricts you; only the compiler is used at build time. Alternative if a strictly OSI tool is required: WiX Toolset (MS-RL). |
| xUnit, Microsoft.NET.Test.Sdk | Apache-2.0 / MIT | Unit tests |
| GitHub Actions (Windows runner) | Free for public repositories | CI build, install and smoke tests |

## Optional, not required, user-installed

| Component | License | Notes |
|---|---|---|
| Ollama (local AI runner) | MIT | Free. NILCE talks to it on `localhost` only; nothing is sent to the internet |
| AI models | **Varies by model** | NILCE does not bundle any model. For a fully open-source stack choose a model under Apache-2.0 or MIT (for example Qwen2.5 and Mistral 7B are Apache-2.0; Llama and Gemma use their own community licenses, which are free but not OSI open source). A vision model (for example `llava` or `qwen2.5vl`) is needed for AI screenshot analysis; without it NILCE reads text from the screenshot with the Windows built-in OCR |
| Microsoft Defender | Part of Windows (proprietary) | NILCE calls it for malware verdicts; it is not redistributed |

The assistant works fully offline without any model: the built-in rule engine and the 16-entry Windows error knowledge base are part of NILCE itself (MIT).

## Not included, and why

- Code-signing certificate: certificates cost money and are not open source; the installer is unsigned and Windows SmartScreen will warn (see `CODE_SIGNING.md`). Free signing for open source is available through programs such as SignPath Foundation once the project is public and has a release history.
