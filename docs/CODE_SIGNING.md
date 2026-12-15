# Code signing

NILCE_Professional_Setup.exe is **not signed yet**. A trusted Authenticode certificate has to be purchased
(OV or EV from a certificate authority, or Azure Trusted Signing). Until then Windows SmartScreen shows
"Windows protected your PC" and the publisher appears as "Unknown publisher". This is expected, not a defect.

To enable signing: add repository secrets `WINDOWS_CERT_PFX_BASE64` and `WINDOWS_CERT_PASSWORD`, then enable the
"Sign installer" step in `.github/workflows/windows-build.yml` and uncomment `SignTool=` in `installer/NILCE.iss`.
