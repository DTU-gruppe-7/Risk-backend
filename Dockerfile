# syntax=docker/dockerfile:1

# Base images are pinned to a digest (immutable). The tag is kept for readability,
# and so Dependabot can find and update them.

# ---------- Build: restore + publish ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src

# Only project and lock files first, so the restore layer is cached until the dependencies change
COPY .config/dotnet-tools.json .config/
COPY Directory.Build.props ./
COPY ["Risk.Api/Risk.Api.csproj", "Risk.Api/packages.lock.json", "Risk.Api/"]
COPY ["Risk.Application/Risk.Application.csproj", "Risk.Application/packages.lock.json", "Risk.Application/"]
COPY ["Risk.Domain/Risk.Domain.csproj", "Risk.Domain/packages.lock.json", "Risk.Domain/"]
COPY ["Risk.Infrastructure/Risk.Infrastructure.csproj", "Risk.Infrastructure/packages.lock.json", "Risk.Infrastructure/"]
# --locked-mode: fails if a package does not match the lock file, instead of silently fetching another version
RUN dotnet tool restore && dotnet restore "Risk.Api/Risk.Api.csproj" --locked-mode

COPY . .
RUN dotnet publish "Risk.Api/Risk.Api.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false

# ---------- Migration bundle ----------
FROM build AS bundle
# The bundle is self-contained and therefore needs restore assets for linux-x64
RUN dotnet restore "Risk.Api/Risk.Api.csproj" --runtime linux-x64 --locked-mode
RUN dotnet ef migrations bundle \
      --project Risk.Infrastructure/Risk.Infrastructure.csproj \
      --startup-project Risk.Api/Risk.Api.csproj \
      --configuration Release \
      --runtime linux-x64 \
      --self-contained \
      --output /app/efbundle

# ---------- Migrator (engangs-container) ----------
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled-extra@sha256:124ea62c9a1cf8315f4110077c90b3fa76300535d3a80999d15e90c969980481 AS migrator
WORKDIR /app
# Single-file bundles extract to $HOME by default. /tmp is the only
# writable path when the container runs read-only.
ENV DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp
COPY --from=bundle /app/efbundle ./efbundle
USER $APP_UID
ENTRYPOINT ["./efbundle"]

# ---------- API (default target, must come last) ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:ec3eec864c197dc642d95cb0c5439cf4c8b8b2d12a1de3d93438580f3dace63e AS api
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Risk.Api.dll"]
