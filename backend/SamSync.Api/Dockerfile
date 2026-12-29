FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
ARG TARGETARCH=amd64
WORKDIR /src

COPY backend/SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Auth/SamSyncOrbit.Auth.csproj backend/SamSyncOrbit.Auth/
COPY backend/SamSyncOrbit.Documents/SamSyncOrbit.Documents.csproj backend/SamSyncOrbit.Documents/
COPY backend/SamSync.Api/SamSync.Api.csproj backend/SamSync.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet restore backend/SamSync.Api/SamSync.Api.csproj -r "$RID"

COPY backend/SamSyncOrbit.SharedData/ backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Auth/ backend/SamSyncOrbit.Auth/
COPY backend/SamSyncOrbit.Documents/ backend/SamSyncOrbit.Documents/
COPY backend/SamSync.Api/ backend/SamSync.Api/
# Health check advice raising (#434) compiles ORBIT's shared rules in (see SamSync.Api.csproj).
COPY orbit/src/Orbit.Core/CaseRaising.cs orbit/src/Orbit.Core/NoticeDays.cs orbit/src/Orbit.Core/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet publish backend/SamSync.Api/SamSync.Api.csproj -c Release -r "$RID" --no-self-contained -o /app/publish /p:UseAppHost=false /p:PublishReadyToRun=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Api.dll"]
