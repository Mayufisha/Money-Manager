# Money Manager 1.0 release preparation

## Current status

The repository is ready to produce a hosted Android internal-testing release. The signed version 2 AAB has been built and verified with the replacement upload key. Public release still depends on external Google Play, Supabase, store-listing, and security-review controls that cannot be completed by source code alone.

## Product decision

SplitFare is the shared-expenses section inside Money Manager. It uses the same signed-in account, transactions, SQLite database, and hosted Supabase backup. The separate Kotlin/MongoDB SplitFare scaffold is retained for reference; it is not part of this release and has not been deleted or archived.

## First-release scope

- Android and Windows.
- Existing accounts, transactions, bank-statement imports, goals, schedules, dashboard, and backup features.
- SplitFare: equal/custom expense shares, participant contacts, balances, manual settlement, and external e-Transfer bank handoff.
- Atomic split persistence, service-level duplicate protection, positive cent-based share validation, and account/parent checks on settlement updates.
- Retryable SplitFare loading, live allocation preview, and recoverable settlement errors.
- Card-test actions hidden in Release builds. Shared invitations, realtime group collaboration, and production card processing are outside this release.

## Publishing prerequisites

These are the remaining external release steps:

1. Sign into Supabase and create/select the dedicated production project. Apply the tracked migrations, validate owner isolation with two accounts, and complete the production checks in `docs/SECURITY.md`.
2. Configure the production URL and **publishable** key using the release scripts or GitHub environment. Never supply a service-role key to the app.
3. Complete the Play upload-key reset with the generated public certificate, then configure the matching keystore and `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON` in the protected `mobile-production` GitHub environment. Run the Android workflow with `publish_to_play=true` and the `internal` track first.
4. Choose Microsoft Store distribution or obtain a trusted Windows code-signing certificate. The existing local-test certificate is not public-release signing material.
5. Keep the registered application ID `dev.samuelmolla.moneymanager` stable and use increasing build numbers for every store upload.
6. Test the signed release builds on an Android device and Windows, including account creation/sign-in/out, account switching, imports, backup restore, and SplitFare. Validate release behavior against the actual production project before approving public access.

## Existing release tooling

- `scripts/Build-AndroidPackage.ps1`: signed APK/AAB, hosted backend required.
- `.github/workflows/android-release.yml`: Android signed release and optional Google Play track publishing workflow; requires the `mobile-production` environment and its signing/backend configuration.
- `scripts/Build-ProductionPackage.ps1`: trusted signed Windows MSIX with hosted backend and no loopback server.
- `docs/DISTRIBUTION.md`: setup and packaging commands for each platform.
- `.github/workflows/dotnet-maui.yml`: tests plus separate Android/Windows compilation jobs, avoiding unsupported iOS/macOS builds on Windows runners.

Do not label unconfigured builds or self-signed local-test packages as the public production release. The repository is release-ready for controlled internal testing, but public availability remains subject to Google Play approval and the external controls above.
