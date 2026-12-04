# FUNCTIONAL-01.9-A - Focused local evidence (2026-12-02)

- Source SHA: `a469b13558eec2c4b2bb8a54e551462775dfefa6`.
- Prior PR #21 head: `4c2cf94720ee4442462bbffff0401a0a5c9f4569`.
- Local Release build: PASS. Unit: 12/12. MongoDB replica set integration: 12/12. No failed or skipped tests reported.
- TRX counters and SHA256 checked from the original local files before this consolidation. Raw TRX stays local (machine metadata); CI generates its own artifacts.
- `019A-Unit.trx`: `28FC2B0F4767F662C74A734C0B413E8909388A25AE4501C939F585DA3DE08DC3`.
- `019A-Integration.trx`: `8D1C3E6B83866A13DEA9F9FBCECF5966B5A6880BA0DE45BACA6B3CE1EBCFC10A`.

Scope: isolated AuthorizationRevision model, strict BSON Int64, absent historical revision as logical zero, transactional CAS, no upsert, overflow rejection, stale observation/write conflict and rollback. SessionVersion is independent. No DI, no API registration, no modification of the current User serializer or writers. No production or existing lab data touched. Byron independent implementation review pending.

CI setup: dedicated ephemeral loopback replica set on port 27032 for the existing integration suite; existing 27018 environment, five suites, security checks and coverage retained. New CI result pending until GitHub Actions completes on the consolidated SHA.

Official AUTH/BOOK/JWT/LOG/MIG/REC/PRIV/KEY/EPOCH/RET/DB/ISO acceptance NOT_RUN. REC/DELTA/BYRON official NOT_RUN. B/C/D remain conditional. Gate SDD-1 NO APROBADO. PR #21 stays Draft. No merges, unilateral OpenAPI changes, migrations, deployments, Atlas/Azure changes or extra spending.
