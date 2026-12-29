# Flexera Community case job (an Azure Container Apps scheduled Job, every 30 minutes).
# Build from backend/:  docker build -f SamSync.FlexeraCases/Dockerfile .
# It needs Chromium, so it is its own image: the automation engine image stays browser-free.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj SamSyncOrbit.Connectors/
COPY SamSync.FlexeraCases/SamSync.FlexeraCases.csproj SamSync.FlexeraCases/
RUN dotnet restore SamSync.FlexeraCases/SamSync.FlexeraCases.csproj -r linux-x64

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Connectors/ SamSyncOrbit.Connectors/
COPY SamSync.FlexeraCases/ SamSync.FlexeraCases/
RUN dotnet publish SamSync.FlexeraCases/SamSync.FlexeraCases.csproj -c Release -r linux-x64 --no-self-contained -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0-noble@sha256:5248d1fe87c7a74753b99db96a1509850cd22329285e614a2b58a21956ab785d AS runtime
WORKDIR /app
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright

COPY --from=build /app/publish ./

# Chromium and its system libraries, from the Playwright version this job was built with (so they always match).
# Playwright's bundled Node needs libatomic1, which the slim .NET runtime image doesn't have.
# The job runs as 'app', so the driver under /app/.playwright must be executable by everyone (publish doesn't keep the bit).
RUN apt-get update \
    && apt-get install -y --no-install-recommends libatomic1 \
    && dotnet SamSync.FlexeraCases.dll install-browsers \
    && chmod -R a+rX /ms-playwright \
    && chmod -R a+rx /app/.playwright \
    && rm -rf /var/lib/apt/lists/*

USER app
# Fail the build, not the first scheduled run, if the app user can't start Playwright's driver.
RUN /app/.playwright/node/linux-x64/node --version
ENTRYPOINT ["dotnet", "SamSync.FlexeraCases.dll"]
