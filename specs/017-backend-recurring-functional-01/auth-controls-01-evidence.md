# AUTH-CONTROLS-01 â€” Isolated Testing

Base: 532eb75b041703c26647236775aac3ef018d921f.

- Local Release build: PASS.
- MongoDB focused integration: 7/7 PASS, zero failed or skipped.
- Normalized unique email index, concurrent insertion, duplicate legacy rejection without deletion.
- Revocation retention through exp + 30 seconds, monotonic extension, concurrent JTI upsert and input/isolation checks.
- AuthControls-Integration.trx SHA256: 68737ECEE3A4D6FE79AF5DD1EE88B626001341A87D476444E0432D665D00A55C.
- Original TRX remains in local evidence; this file is a sanitized summary.

No API/DI registration, TTL activation, purge, migration or modification of active labs. Institutional email policy and real JWT/Logout integration pending. Official acceptance NOT_RUN; Gate SDD-1 NO APROBADO. No merge or deployment.
