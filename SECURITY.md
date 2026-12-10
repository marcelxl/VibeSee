# Security Policy

## Supported Versions

| Version | Support |
| --- | --- |
| 1.5.x | Supported |
| < 1.5 | Unsupported |

## Reporting a Vulnerability

Please report vulnerabilities using GitHub Private Vulnerability Reporting: open the repository's **Security** tab and select **Report a vulnerability**. Do not open a public issue.

VibeSee runs fully locally as a Windows desktop application and includes zero telemetry.

## Verifying Downloads

VibeSee release binaries are currently unsigned open-source builds compiled transparently using GitHub Actions. Before running a downloaded portable ZIP or installer, verify its SHA-256 checksum against `SHA256SUMS.txt` from the same release.

Windows SmartScreen may warn about an unsigned download. After verifying the checksum, select **More info**, then **Run anyway** only if you choose to proceed.
