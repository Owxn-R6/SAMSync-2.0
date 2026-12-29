# Build from the repository root (docker build -f backend/SamSync.Automation/Dockerfile .),
# because SamSyncOrbit.SnowAtlas compiles ORBIT's Snow Atlas reader straight from orbit/src/Orbit.Core.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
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

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Automation.dll"]
