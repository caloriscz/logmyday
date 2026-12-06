---
layout: default
title: Docker Deployment Overview
parent: Setup and Installation
nav_order: 2
---

# Docker Deployment Overview

This page summarizes the containerized runtime that ships with LogMyDay. Use it when you need a refresher on the moving parts or want to verify that the host is correctly configured.

## Key Assets

| File | Purpose |
| --- | --- |
| `Dockerfile` | Multi-stage build that compiles Tailwind assets, publishes the .NET app, and runs as a non-root user on port 9099. |
| `docker-compose.yml` | Defines the `logmyday-app` service, health checks, secrets mount, and the persistent volumes for the data, the logs and the Data Protection keys. |
| `.dockerignore` | Excludes source artifacts, secrets, and mobile projects from the build context. |
| `docker-config/` | Where to keep an optional `appsettings.Docker.json` that you mount into the container to change settings without rebuilding. |
| `secrets/*.txt` | Docker secrets consumed through `/run/secrets/` when running with Compose. |

## Quick Start

```powershell
# 1. Provide runtime values
Copy-Item .env.example .env
# Populate ADMIN_EMAIL, SMTP configuration and rate limit values.

# 2. Provide secrets (kept out of git)
Copy-Item secrets\smtp_password.txt.example secrets\smtp_password.txt
Copy-Item secrets\admin_password.txt.example secrets\admin_password.txt
# Fill the files with real credentials; admin_password.txt holds the first admin's password.

# 3. Build and launch
docker compose up --build -d

# 4. Check container health
docker ps
docker inspect --format='{{json .State.Health}}' logmyday-app
```

`docker ps` shows the container as `healthy` once `/health` answers 200. The check runs every 30 seconds after a start period of 60 seconds, and three failures in a row make the container `unhealthy`.

The first start creates an administrator with the email in `ADMIN_EMAIL` and the password from `secrets/admin_password.txt` (at least 10 characters); see [First admin](#first-admin).

The app answers on port `9099` of this computer only (`127.0.0.1`), and it signs you in only over HTTPS. Open it through a reverse proxy that serves HTTPS; see [HTTPS and the reverse proxy](#https-and-the-reverse-proxy).

## HTTPS and the reverse proxy

LogMyDay signs you in only over HTTPS: the sign-in cookie and the protection of its forms refuse plain HTTP. The container speaks plain HTTP on port 9099, so a reverse proxy (nginx, Caddy, Traefik, …) serves the app over HTTPS and passes the requests on. A page opened over plain HTTP answers 400 with a page that says so.

The proxy has to:

- **Pass on the original `Host` header.** The app checks it against `ALLOWED_HOSTS` and calls its own API at that name.
- **Send `X-Forwarded-Proto: https`**, so that the app knows the browser used HTTPS.
- **Send `X-Forwarded-For`** with the client's address. The sign-in rate limit and lockout count attempts per address; without it, every client has the proxy's address, and one client's failed attempts block the others.
- **Pass WebSockets on.** The pages keep a WebSocket open to the server.

`docker-compose.yml` sets `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, which makes the app trust `X-Forwarded-Proto` and `X-Forwarded-For`. It trusts them from whoever sends them: a client that reaches port 9099 directly could claim any address and get around the rate limit and the lockout, or claim HTTPS where there is none. That is why `docker-compose.yml` publishes the port on `127.0.0.1` only. Keep it so:

- **Proxy on the same computer:** pass requests to `http://127.0.0.1:9099`.
- **Proxy in a container:** put it on `logmyday-network` and pass requests to `http://logmyday-app:9099`.
- **Proxy on another computer:** publish the port on all interfaces (`"9099:9099"` under `ports`), and let a firewall admit only the proxy's address to port 9099.

The app calls its own API at the address the browser used, such as `https://logmyday.example.com`, so the container has to reach that address too and trust its certificate. A certificate from a public authority such as Let's Encrypt is trusted; a self-signed one is not.

With nginx on the same computer:

```nginx
# In the http block: what to send as Connection, for WebSockets
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    server_name logmyday.example.com;
    ssl_certificate     /etc/ssl/logmyday.example.com.crt;
    ssl_certificate_key /etc/ssl/logmyday.example.com.key;

    location / {
        proxy_pass         http://127.0.0.1:9099;
        proxy_http_version 1.1;
        proxy_set_header   Host $host;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header   Upgrade $http_upgrade;
        proxy_set_header   Connection $connection_upgrade;
        proxy_read_timeout 300s;
    }
}
```

Caddy and Traefik pass on `Host`, send both headers and pass WebSockets on by default; Caddy also gets the certificate itself:

```text
logmyday.example.com {
    reverse_proxy 127.0.0.1:9099
}
```

Without Docker, set the environment variable `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` for the app behind a proxy, under the same condition: nothing but the proxy reaches the app's port. IIS needs none of this: it serves HTTPS itself.

### The MCP endpoint behind the proxy

The built-in [MCP server](../features/mcp.md) lives on the same port at `/mcp`; nothing extra needs to be exposed. Two more proxy requirements apply to that path:

- **Forward the `Authorization` header** — API keys travel as `Authorization: Bearer lmd_…`. Some proxies strip it by default.
- **Do not buffer responses** — the endpoint streams server-sent events. With nginx, in the same `server` block:

```nginx
location /mcp {
    proxy_pass         http://127.0.0.1:9099;
    proxy_http_version 1.1;
    proxy_set_header   Authorization $http_authorization;
    proxy_set_header   Host $host;
    proxy_set_header   X-Forwarded-Proto $scheme;
    proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;
    proxy_buffering    off;
    proxy_cache        off;
    proxy_read_timeout 300s;
}
```

Traefik and Caddy stream by default and forward the header unless configured otherwise.

## First admin

A new installation has no account, so its first start creates an administrator with the email in `ADMIN_EMAIL` (in `.env`) and the password from the `admin_password` secret (`secrets/admin_password.txt`, at least 10 characters). Spaces and line breaks around the password are dropped. Without either, the app stops at start and the container keeps restarting; `docker compose logs logmyday-app` shows why. Sign in with that email. Later starts ignore both, so once you have signed in you can empty the file.

An installation that already has accounts never uses the password, but Compose still expects the file: create `secrets/admin_password.txt` before you upgrade, and leave it empty. Without the file, Docker puts an empty folder of that name in its place; delete the folder before you create the file.

## Allowed hosts

The app calls its own API at the host name of the request, and without `PASSWORD_RESET_URL` it also puts that name into the password reset link. On an installation that others can reach, list the names you use in `ALLOWED_HOSTS` (`.env`), for example `logmyday.example.com;localhost`. A request for any other name is then refused with 400, so a forged `Host` header can't send the app or a reset link elsewhere. Names only, without ports. Keep `localhost`: the container's health check uses it.

Without Docker, set `AllowedHosts` in `appsettings.json`. On IIS, a binding with a host name does the same.

## Secrets & Configuration Flow

The image contains no `appsettings.json`. The container's settings come from these, and a later one wins:

1. **`appsettings.Docker.json`**, only if you mount one at `/app/appsettings.Docker.json`; see `docker-config/README.md`. The image has none.
2. **Environment variables** from `docker-compose.yml` and `.env`.
3. **Docker secrets**, files under `/run/secrets/`, read when `ASPNETCORE_ENVIRONMENT=Docker`.

## Logs

The container logs to the console, so `docker compose logs -f logmyday-app` follows it, and keeps the same log in daily files, `/app/Logs/logmyday<date>.log`, on the `logmyday-logs` volume. The log level is Information, with ASP.NET Core, System and EF Core at Warning. These are the app's defaults for a configuration that names no Serilog sinks. A `Serilog` section in a mounted `appsettings.Docker.json`, or `Serilog__...` environment variables, change them: its `MinimumLevel` changes the levels only, and its `WriteTo` replaces the console and the file.

## Database

LogMyDay stores its data in SQLite files in one folder. In the container the folder is `/app/data`: `DB_PATH` names the platform database (`/app/data/logmyday.db`, accounts and settings), and each user's database is in `/app/data/users`. `docker-compose.yml` keeps `/app/data` on the `logmyday-data` volume so the databases survive container restarts and rebuilds. Mount the whole folder, not the single file.

```yaml
# docker-compose.yml snippet
environment:
  - DB_PATH=${DB_PATH:-/app/data/logmyday.db}
volumes:
  - logmyday-data:/app/data
```

> 💡 **Tip**: Back up the volume, or use the Backup page's **Export Whole Installation** to download an archive of the database files. See [Data, Backup and Upgrade](data-and-backup.md).

### Upgrading a v0.7.2 or v0.7.3 installation on SQL Server

Up to v0.7.3, the container reached SQL Server through `DB_HOST`, `DB_NAME`, `DB_USER` and the `db_password` secret. This version runs on SQLite only. Before you upgrade:

1. On v0.7.2 or v0.7.3, download the database with **Backup → Export Whole Database**.
2. Use the new `docker-compose.yml`, so that `/app/data` is on the `logmyday-data` volume, and put the exported file there under the name that `DB_PATH` gives (`logmyday.db` by default).
3. Remove `DB_HOST`, `DB_NAME`, `DB_USER` and the `db_password` secret from your configuration.

While any of those settings is present and there is no SQLite database at `DB_PATH`, the app stops at start and the container keeps restarting; `docker compose logs logmyday-app` shows the error, which says how to move. Once the database is there, leftover settings are ignored, with a warning in the log.

## Data Protection keys

The app's Data Protection keys sign the sign-in cookies and the tokens of open forms, and they encrypt the AI key stored on **Settings → AI Assistant Configuration**. In the container the keys are in `/app/DataProtection-Keys`. `docker-compose.yml` keeps that folder on the `logmyday-keys` volume, so a rebuilt or recreated container finds the same keys.

```yaml
# docker-compose.yml snippet
volumes:
  - logmyday-keys:/app/DataProtection-Keys
```

When the keys are lost, for example with `docker compose down -v`, which deletes the volumes:

- everyone has to sign in again, and forms left open have to be reloaded;
- the stored AI key can't be decrypted. It is ignored, so the assistant uses the `ai_api_key` secret if there is one, or no key; **Settings** says so until you enter the key again.

The keys aren't on the `logmyday-data` volume, so neither **Export Whole Installation** nor a backup of that volume contains them. To move an installation to another host with its sign-ins and its stored AI key, back up the `logmyday-keys` volume too. Keep that copy as private as a password: with the keys, anyone can make sign-in cookies for this installation.

### Upgrading from v0.7.2 or v0.7.3

Up to v0.7.3 the keys lived only inside the container, so the first `docker compose up --build -d` with the new `docker-compose.yml` starts with an empty `logmyday-keys` volume and signs everyone out once. To keep the sign-ins and the stored AI key, copy the keys out of the old container before the upgrade and into the new one after it:

```powershell
docker cp logmyday-app:/app/DataProtection-Keys ./DataProtection-Keys
docker compose up --build -d
docker cp ./DataProtection-Keys/. logmyday-app:/app/DataProtection-Keys/
docker compose restart logmyday-app
```

Then delete the local `DataProtection-Keys` copy.

## Maintenance Tips

- Rotate secrets and regenerate the container with `docker compose up --build`.
- Use `docker compose logs -f logmyday-app` to follow the log; the daily files are on the `logmyday-logs` volume (see [Logs](#logs)).
- Apply OS security updates by rebuilding the image regularly—base images are not auto-patched.
- Keep the `.env` and `secrets/` copies out of version control; templates ending with `.example` are safe to commit.
