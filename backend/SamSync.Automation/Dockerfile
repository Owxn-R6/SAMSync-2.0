# Build from the repository root (docker build -f backend/SamSync.Automation/Dockerfile .),
# because SamSyncOrbit.SnowAtlas compiles ORBIT's Snow Atlas reader straight from orbit/src/Orbit.Core.
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src

COPY backend/SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Auth/SamSyncOrbit.Auth.csproj backend/SamSyncOrbit.Auth/
COPY backend/SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj backend/SamSyncOrbit.Connectors/
COPY backend/SamSyncOrbit.SnowAtlas/SamSyncOrbit.SnowAtlas.csproj backend/SamSyncOrbit.SnowAtlas/
COPY backend/SamSync.Automation/SamSync.Automation.csproj backend/SamSync.Automation/
RUN dotnet restore backend/SamSync.Automation/SamSync.Automation.csproj

COPY backend/SamSyncOrbit.SharedData/ backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Auth/ backend/SamSyncOrbit.Auth/
COPY backend/SamSyncOrbit.Connectors/ backend/SamSyncOrbit.Connectors/
COPY backend/SamSyncOrbit.SnowAtlas/ backend/SamSyncOrbit.SnowAtlas/
COPY orbit/src/Orbit.Core/Json.cs orbit/src/Orbit.Core/SnowAtlas.cs orbit/src/Orbit.Core/TechHealth.cs orbit/src/Orbit.Core/AgentSystems.cs orbit/src/Orbit.Core/MadeUpAtlas.cs orbit/src/Orbit.Core/NoticeDays.cs orbit/src/Orbit.Core/
COPY orbit/demo/fake-atlas/scenarios.json orbit/demo/fake-atlas/
COPY backend/SamSync.Automation/ backend/SamSync.Automation/
RUN dotnet publish backend/SamSync.Automation/SamSync.Automation.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Automation.dll"]
