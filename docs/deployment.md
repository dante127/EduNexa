# Deployment & operations runbook

Production deployment for a single-school installation. Companion documents:
`security-plan.md` (controls), `implementation-plan.md` §M9 (scope), and the top-level
`README.md` (development quick start).

---

## 1. Topology

```
browser ──HTTPS──► Caddy (proxy, TLS) ──HTTP──► web (Next.js, port 3000)
                                                    │ /api/* proxied
                                                    ▼
                                            api (ASP.NET Core, port 8080)
                                                    │
                                                    ▼
                                            db (PostgreSQL 17, internal only)
```

- Only the proxy publishes ports (80/443). The API and database are reachable only inside
  the compose network.
- The browser sees a single origin, so the refresh cookie is first-party and CORS stays
  empty. `Cors__AllowedOrigins__0` is still set to the public host for defence in depth.
- Uploaded documents are stored on the `schoolos-storage` volume and served **only** by an
  authorized API download endpoint. Caddy explicitly 404s `/storage/*`.

## 2. Prerequisites

| Item | Requirement |
|---|---|
| Docker Engine / Desktop | 24+ with compose v2 |
| Host | 2 vCPU, 4 GB RAM, 20 GB disk minimum; 4 vCPU / 8 GB for > 1,000 students |
| DNS | `PUBLIC_HOST` A/AAAA record pointing at the host |
| Ports | 80 and 443 free (Caddy obtains certificates automatically) |
| Off-host storage | A place for nightly `pg_dump` archives and volume backups |

## 3. First deployment

```bash
git clone <repository> schoolos && cd schoolos

# 1. Secrets — generate, never commit
cat > .env <<'EOF'
POSTGRES_PASSWORD=<openssl rand -base64 24>
JWT_SIGNING_KEY=<openssl rand -base64 48>
PUBLIC_HOST=school.example.com
SMTP_HOST=smtp.example.com
SMTP_PORT=587
SMTP_USE_SSL=true
SMTP_FROM_ADDRESS=no-reply@school.example.com
EOF
chmod 600 .env

# 2. Build and start
docker compose -f docker-compose.prod.yml up -d --build

# 3. Apply migrations with the self-contained bundle (§5); the runtime image has no SDK
./deploy/migrate.sh --dry-run   # optional: list what will run
./deploy/migrate.sh

# 4. Back up before taking traffic
BACKUP_DIR=/var/backups/schoolos ./deploy/backup.sh

# 5. Verify
curl -fsS https://$PUBLIC_HOST/en/login          # TLS + web
docker compose -f docker-compose.prod.yml exec api \
  curl -fsS http://127.0.0.1:8080/health/live
docker compose -f docker-compose.prod.yml exec api \
  curl -fsS http://127.0.0.1:8080/health/ready
```

The compose file declares `name: schoolos-prod`, so production containers and volumes
(`schoolos-prod_*`) never collide with the development stack in `docker-compose.yml`
(`schoolos_*`). Never point both files at the same host and expect shared data: they are
deliberately separate.

`/health/live` answers as soon as the process is up; `/health/ready` additionally touches
the database. Point the orchestrator's readiness probe at `/health/ready`.

> The API refuses to start when `Jwt:SigningKey` is missing, shorter than 32 characters,
> or equal to the development key while `ASPNETCORE_ENVIRONMENT=Production`.

## 4. Zero-downtime upgrade

```bash
git fetch && git checkout <release-tag>

# 1. Back up first (see §6). Never migrate without a fresh dump.
./deploy/backup.sh

# 2. Build the new images while the old ones keep serving
docker compose -f docker-compose.prod.yml build

# 3. Migrate, then roll the API and web containers
./deploy/migrate.sh
docker compose -f docker-compose.prod.yml up -d --no-build api web proxy

# 4. Confirm
docker compose -f docker-compose.prod.yml ps
docker compose -f docker-compose.prod.yml exec api curl -fsS http://localhost:8080/health/ready
```

Rollback: `git checkout <previous-tag>`, rebuild, and restore the dump if the release
included a destructive migration. Migrations in this project are additive; the only
expected manual step is restoring a backup after an accidental data change.

## 5. Migration bundle (no SDK in production)

The runtime image has no .NET SDK, so `dotnet ef` cannot run inside it. Ship a
self-contained bundle instead and apply it with `deploy/migrate.sh`:

```bash
# On a build machine with the SDK (once per release)
dotnet ef migrations bundle \
  --project src/SchoolOS.Infrastructure \
  --startup-project src/SchoolOS.Api \
  --configuration Release \
  --self-contained -r linux-x64 \
  --output artifacts/efbundle-linux-x64

# On the host: copies the bundle into the api container and runs it there
./deploy/migrate.sh
./deploy/migrate.sh --dry-run      # list pending migrations without applying
```

The script copies the bundle and runs it inside the API container, so the connection
string comes from that container's environment — the database password never appears on
the command line or in shell history.

The bundle applies every pending migration in one transaction per migration and is safe to
re-run (it exits 0 when the schema is current). Keep the bundle with the release artefacts
so a rollback can re-apply the same schema. `artifacts/` is git-ignored: a bundle is built,
not committed.

## 6. Backups

`deploy/backup.sh` writes a compressed `pg_dump` plus a copy of the upload volume and keeps
14 daily copies by default. Schedule it with cron or a systemd timer:

```cron
# /etc/cron.d/schoolos-backup — 02:15 every night
15 2 * * * root cd /opt/schoolos && BACKUP_DIR=/var/backups/schoolos ./deploy/backup.sh >> /var/log/schoolos-backup.log 2>&1
```

**Restore drill (perform once per quarter and before any upgrade):**

```bash
# 1. Stop the API so nothing writes during the restore
docker compose -f docker-compose.prod.yml stop api web

# 2. Drop and recreate the schema from the dump (--clean in the dump handles drops)
gunzip -c /var/backups/schoolos/schoolos-2026-12-06.sql.gz \
  | docker compose -f docker-compose.prod.yml exec -T db \
      psql -U schoolos -d schoolos

# 3. Restore uploads
docker run --rm \
  -v schoolos-prod_schoolos-storage:/data \
  -v /var/backups/schoolos:/backup:ro \
  alpine sh -c 'rm -rf /data/* && tar xzf /backup/storage-2026-12-06.tar.gz -C /data'

# 4. Start and verify
docker compose -f docker-compose.prod.yml start api web
docker compose -f docker-compose.prod.yml exec api curl -fsS http://127.0.0.1:8080/health/ready
```

Record the drill (date, dump, restore duration, verified login + one report export) in the
operations log. The audit trail is inside the dump, so a restore also restores history.

**Drill performed 2026-12-07** against a real `docker-compose.prod.yml` stack (PostgreSQL 17,
migration bundle, API and web images): dropped `audit.audit_logs` to simulate loss, restored
the dump, confirmed the table was back with the append-only trigger active (an `UPDATE` and a
`DELETE` were both rejected with `audit.audit_logs is append-only`), and `/health/ready`
returned 200 afterwards. Total restore time for the empty schema was under 5 seconds.

## 7. Routine operations

| Task | Command |
|---|---|
| Tail API logs | `docker compose -f docker-compose.prod.yml logs -f api` |
| Tail proxy logs | `docker compose -f docker-compose.prod.yml logs -f proxy` |
| Restart API only | `docker compose -f docker-compose.prod.yml restart api` |
| Disk usage | `docker system df` and `du -sh /var/lib/docker/volumes/schoolos_*` |
| Certificate status | `docker compose -f docker-compose.prod.yml logs proxy \| grep -i certificate` |
| Check pending migrations | `./deploy/migrate.sh --dry-run` |
| Verify audit append-only trigger | see §9 |
| Deleted document sweep | runs hourly; set `Storage__SweepEnabled=false` on extra app instances so only one sweeps |

## 8. Monitoring & alerts

Minimum viable monitoring for a single deployment:

1. **Uptime**: HTTP probe on `https://$PUBLIC_HOST/en/login` every minute, alert after 3
   consecutive failures.
2. **Readiness**: probe `http://api:8080/health/ready` from inside the network; alert when
   it fails for 2 minutes (database unreachable).
3. **Disk**: alert when the host volume exceeds 80 %.
4. **Backup age**: alert when the newest dump in `BACKUP_DIR` is older than 26 hours.
5. **HTTP 5xx rate**: alert above 1 % of requests over 5 minutes (proxy access logs).
6. **Audit growth**: `select count(*) from audit.audit_logs` trends — a sudden flat line
   during business hours usually means writes are failing.

Logs are written to stdout as structured JSON-ready lines with a correlation id per
request (Serilog). Ship them with the platform's log driver; do not write them inside the
container filesystem.

## 9. Security operations

- **Secrets**: only in `.env` on the host (mode 600) or the platform's secret store. To
  rotate the JWT key, change `JWT_SIGNING_KEY`, restart the API, and accept that all
  sessions are invalidated (refresh tokens are validated against the key too).
- **Audit log spot check** (quarterly, and after every incident):

  ```sql
  -- 1. The trail is append-only: this must fail with a trigger error.
  UPDATE audit.audit_logs SET action = 'Tamper' WHERE id = (SELECT id FROM audit.audit_logs LIMIT 1);

  -- 2. No secret-looking keys in change payloads.
  SELECT count(*) FROM audit.audit_logs
   WHERE changes::text ~* '(password|token|secret|signingkey|authorization)';

  -- 3. Coverage: one entry per financial mutation in the last day.
  SELECT action, module, count(*) FROM audit.audit_logs
   WHERE created_at > now() - interval '1 day'
   GROUP BY action, module ORDER BY 3 DESC;
  ```

  Expect 0 rows from query 2. If it returns anything, treat it as a defect: the writer
  redacts those keys and a hit means a new code path bypassed it.

- **Dependency scans**: `dotnet list SchoolOS.sln package --vulnerable --include-transitive`
  and `npm audit --omit=dev --prefix src/web` on every release; block on high/critical.
- **Rate limits**: the auth policy (10/min/IP) and uploads policy (20/min/user) are
  configuration-driven. `ForwardedHeaders__Enabled` and `ForwardedHeaders__TrustAnyProxy`
  are set in `docker-compose.prod.yml` so the API reads the real client IP forwarded by the
  proxy chain — without them every client would share one bucket and the audit trail would
  show the proxy's address instead of the user's. Verify after deployment by sending 11
  failed logins and expecting `429` on the last one; a second client must still be served.
  Only enable `TrustAnyProxy` where the API is not directly reachable (as in this compose
  profile): trusting a header from an arbitrary caller lets anyone spoof their IP.

## 10. Incident checklist

1. Capture `docker compose ps`, recent `api`/`proxy` logs, and the failing request's
   correlation id before restarting anything.
2. If the database is unreachable: check `db` health, disk space, and connections; restore
   from §6 only when the volume is corrupt.
3. If logins fail for everyone: verify `JWT_SIGNING_KEY` was not rotated mid-session and
   that the clock is synchronised (JWT validation allows 5 minutes' skew).
4. If exports fail with `export_too_large`, narrow the filters — the cap is 10,000 rows by
   design (docs/requirements.md §5).
5. After recovery, run the §9 audit spot check and note the incident in the operations log.

## 11. Capacity notes

- Row estimates for a 1,000-student school after five years: ~5,000 enrolments, ~1.5M
  attendance records, ~200k grades, ~50k payments, ~500k audit rows. All report queries
  are filtered by year/term and backed by the indexes added in the `ReportsIndexes`
  migration; worst-case report reads stay well under the 500 ms p95 target on 2 vCPU.
- The audit table is the fastest-growing one. At ~500k rows/year it remains small; if a
  deployment exceeds ~10M rows, archive rows older than the retention policy with
  `COPY (SELECT ...) TO` before deleting, and never `DELETE` without first exporting.
