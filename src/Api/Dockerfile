# syntax=docker/dockerfile:1.7-labs
# DEPLOY-API: the production API image. Build context = the repository root:
#   docker build -f src/Api/Dockerfile -t ams-api .
# Multi-stage: the SDK restores and publishes; the runtime stage holds only the published app, runs as the image's
# non-root user ($APP_UID), listens on :8080 and keeps ICU on (Arabic collation and sorting need it).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# Restore layer: only the files restore reads, so a code-only change reuses it.
COPY global.json Directory.Build.props Directory.Packages.props Ams.Modular.slnx .editorconfig ./
COPY --parents src/**/*.csproj ./
# extra_ca (optional BuildKit secret): a TLS-inspecting proxy's CA, for building behind one
# (`--secret id=extra_ca,src=<ca.pem>`). Absent in CI; never stored in a layer.
# The packages stay IN this layer (no cache mount): a cached restore layer must carry them, or the publish below
# (--no-restore) finds none on a runner whose BuildKit cache mount is empty (a PR changing src/ broke on exactly that).
RUN --mount=type=secret,id=extra_ca,required=false \
    if [ -s /run/secrets/extra_ca ]; then \
      cat /etc/ssl/certs/ca-certificates.crt /run/secrets/extra_ca > /tmp/ca.pem && export SSL_CERT_FILE=/tmp/ca.pem; \
    fi \
    && dotnet restore src/Api/Api.csproj \
    && rm -f /tmp/ca.pem

COPY src/ src/
RUN dotnet publish src/Api/Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# curl: the HEALTHCHECK below and deploy.sh's readiness probe (the aspnet image ships neither curl nor wget).
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/uploads \
    && chown "$APP_UID" /data/uploads

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    FileStorage__RootPath=/data/uploads

WORKDIR /app
COPY --from=build /app .

USER $APP_UID
EXPOSE 8080
VOLUME ["/data/uploads"]

HEALTHCHECK --interval=15s --timeout=5s --start-period=60s --retries=5 \
    CMD curl -fsS http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "Api.dll"]
