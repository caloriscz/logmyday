# Docker Configuration Directory

A place for an optional `appsettings.Docker.json`, to change the container's settings without rebuilding the image. The image itself contains no `appsettings.json` or `appsettings.Docker.json`: it runs on the app's defaults, the environment variables of `docker-compose.yml` and `.env`, and the Docker secrets.

## appsettings.Docker.json

The container runs with `ASPNETCORE_ENVIRONMENT=Docker`, so the app reads `/app/appsettings.Docker.json` when it exists. Environment variables and secrets still win over it.

To use one, create `docker-config/appsettings.Docker.json` and mount it read-only in `docker-compose.yml`:

```yaml
services:
  logmyday-app:
    volumes:
      - ./docker-config/appsettings.Docker.json:/app/appsettings.Docker.json:ro
```

For example, more detail in the log:

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Debug",
      "Override": {
        "Microsoft.EntityFrameworkCore": "Warning"
      }
    }
  }
}
```

Without a `Serilog` section the container logs to the console and to daily files in `/app/Logs`, at Information. A `MinimumLevel` changes the levels only; a `WriteTo` replaces the console and the file. See "Logs" in [Docker Deployment](../docs/setup/docker-deployment.md).

## Keep secrets out of it

Passwords and keys belong in `secrets/` (Docker secrets), not in this file. If a file here holds anything sensitive, keep it out of git:

```
docker-config/appsettings.Docker.json
docker-config/*.sensitive.json
```
