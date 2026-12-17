# Deploying CamCare (Phase 12)

One Linux server runs everything with Docker:

| Container | What it does |
|---|---|
| `db` | PostgreSQL 16. Not reachable from outside the server. |
| `api` | The .NET API (`camcare-backend`), in Production mode. |
| `web` | Caddy, serving the website (`camcare-web`). It also handles HTTPS (free Let's Encrypt certificates, renewed automatically) and passes `/api`, `/hubs` and `/health` to the API. |
| `backup` | A compressed database copy every night at 02:30 (Phnom Penh time) into `deploy/backups/`. The last 14 are kept. |

## What you need first

- [ ] **A server:** Ubuntu 24.04, 2 vCPU, 2–4 GB RAM, 50 GB disk, in **Singapore** (closest to Cambodia). For example a DigitalOcean, Vultr or Hetzner droplet, about $12–24 a month. Use an SSH key, not a password.
- [ ] **SMS:** an account with the SMS provider. The API will not start in Production without one, because nobody could sign in.
- [ ] **Bakong:** your merchant account ID and an Open API token.
- [ ] **Cloudflare R2:** a private bucket and a **new** access key. Rotate the old one.
- [ ] **A domain:** optional at first. Until then, use `<server-ip-with-dashes>.sslip.io`.

## First setup (about 20 minutes)

On the server, as a normal user with sudo:

```bash
# 1. Docker and a firewall that only lets SSH and the website in
curl -fsSL https://get.docker.com | sudo sh
sudo usermod -aG docker $USER && newgrp docker
sudo ufw allow OpenSSH && sudo ufw allow 80/tcp && sudo ufw allow 443 && sudo ufw --force enable

# 2. The code
git clone https://github.com/<you>/CamCareApp.git ~/CamCareApp
cd ~/CamCareApp/deploy

# 3. Settings
cp .env.example .env
nano .env            # fill in every value (see the comments in the file)
chmod 600 .env

# 4. Start
docker compose up -d --build
docker compose logs -f api     # wait for "Now listening on"; Ctrl+C to stop watching
```

Open `https://<CAMCARE_HOST>/admin/sign-in`. Sign in with `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD`, and set up the authenticator. Then remove the seed password and restart:

```bash
nano .env                      # empty SEED_ADMIN_PASSWORD=
docker compose up -d
```

## Updating to a new version

```bash
cd ~/CamCareApp && git pull
cd deploy && docker compose up -d --build
```

A database change (a new file in `camcare-backend/db/migrations/`) is applied by hand. Its notes will say so:
`docker compose exec -T db psql -U postgres -d camcare < ../camcare-backend/db/migrations/<file>.sql`

## Backups

- **Where they are:** `deploy/backups/camcare-YYYY-MM-DD.dump`.
- **Make one now:** `docker compose exec backup sh -c 'pg_dump --format=custom > /backups/manual-$(date +%F-%H%M).dump'`
- **Restore one** (replaces the current data):
  ```bash
  docker compose stop api
  docker compose exec -T db pg_restore -U postgres -d camcare --clean --if-exists < backups/<file>.dump
  docker compose start api
  ```
- **Keep a copy off the server**, for example once a week: `scp server:~/CamCareApp/deploy/backups/*.dump ~/CamCare-backups/`.
- **Also back up** the `camcare-prod_apikeys` volume. It holds the key that protects the admins' authenticator secrets:
  `docker run --rm -v camcare-prod_apikeys:/k -v $PWD/backups:/b alpine tar czf /b/apikeys.tgz -C /k .`

## Checking on it

- **Is it up:** `curl https://<CAMCARE_HOST>/health/ready` answers `Healthy`.
- **Logs:** `docker compose logs --tail 200 api` (or `web`, `backup`).
- **Disk and memory:** `df -h` and `docker stats --no-stream`.

## Moving to a real domain

1. Point an `A` record for the domain at the server's IP.
2. Set `CAMCARE_HOST=yourdomain` in `.env`.
3. Run `docker compose up -d`. Caddy gets the new certificate by itself.
4. Change the iPhone app's API address in `AppConfig` to the new domain, then build a new version.
