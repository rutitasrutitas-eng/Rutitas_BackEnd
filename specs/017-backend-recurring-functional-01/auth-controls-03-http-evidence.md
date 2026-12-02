# AUTH-CONTROLS-03 - HTTP Testing

Base: ce7992ce483e3f0cd7bbedc042877e107057cf63.

- Release build: PASS.
- Four focused xUnit HTTP cases: 4/4 PASS, zero failed or skipped.
- Real ASP.NET Core controllers and JWT middleware in TestServer; isolated MongoUserRepository and IsolatedAuthControls supplied through test DI.
- Normalized concurrent registration: 201/409 and exactly one persisted user.
- Login, profile PATCH and persisted profile: PASS.
- Logout marker persists through exp + 30s; revoked JWT rejected; second session remains valid.
- JWT inside/outside ClockSkew verified; no TTL or automatic purge.
- AuthControls03-Http.trx SHA256: 7261385F55257F9D252F1A0A24409452A3BB42224FD433BAE477A92BCAE7DEA6.
- Original TRX retained locally; this is a sanitized summary. Independent review of these HTTP tests pending.

No API registration or DI changes outside the test host. No Android E2E claim, no transactional Logout acceptance, no connected recurrent writes, migration, purge, merge or deployment. Official acceptance NOT_RUN; Gate SDD-1 NO APROBADO.
