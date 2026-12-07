# syntax=docker/dockerfile:1
# SchoolOS API image. Build from the repository root:
#   docker build -f src/SchoolOS.Api/Dockerfile -t schoolos-api .
#
# Secrets are never baked in: connection string, JWT key and SMTP settings are supplied at
# run time through the environment (docs/deployment.md "Secrets").

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so a source-only change does not re-download packages.
COPY global.json Directory.Build.props ./
COPY src/SchoolOS.Domain/SchoolOS.Domain.csproj src/SchoolOS.Domain/
COPY src/SchoolOS.Application/SchoolOS.Application.csproj src/SchoolOS.Application/
COPY src/SchoolOS.Infrastructure/SchoolOS.Infrastructure.csproj src/SchoolOS.Infrastructure/
COPY src/SchoolOS.Api/SchoolOS.Api.csproj src/SchoolOS.Api/
RUN dotnet restore src/SchoolOS.Api/SchoolOS.Api.csproj

COPY src/ src/
RUN dotnet publish src/SchoolOS.Api/SchoolOS.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

# Uploaded student documents live outside the image; mount a volume at /app/storage and
# point Storage__Root at it. The directory is never served by a static file handler.
# curl is only present for the container healthcheck.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /app/storage \
    && chown -R app:app /app

COPY --from=build --chown=app:app /app/publish ./
USER app

EXPOSE 8080

# 127.0.0.1, not localhost: the health probe should not depend on how the image resolves
# localhost (IPv6 vs IPv4) when Kestrel binds IPv4.
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD ["/bin/sh", "-c", "curl -fsS http://127.0.0.1:8080/health/live || exit 1"]

ENTRYPOINT ["dotnet", "SchoolOS.Api.dll"]
