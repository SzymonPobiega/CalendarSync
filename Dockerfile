# Multi-arch build:  docker buildx build --platform linux/arm64,linux/amd64 -t ghcr.io/<you>/calsync:latest --push .
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY CalSync.slnx ./
COPY src/CalSync/CalSync.csproj src/CalSync/
COPY tests/CalSync.Tests/CalSync.Tests.csproj tests/CalSync.Tests/
RUN dotnet restore src/CalSync
COPY src src
RUN dotnet publish src/CalSync -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_EnableDiagnostics=0 CALSYNC_CONFIG_FILE=/config/calsync.json
ENTRYPOINT ["dotnet", "CalSync.dll"]
