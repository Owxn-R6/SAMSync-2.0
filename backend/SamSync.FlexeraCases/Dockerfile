# Flexera Community case job (an Azure Container Apps scheduled Job, every 30 minutes).
# Build from backend/:  docker build -f SamSync.FlexeraCases/Dockerfile .
# It needs Chromium, so it is its own image: the automation engine image stays browser-free.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj SamSyncOrbit.Connectors/
COPY SamSync.FlexeraCases/SamSync.FlexeraCases.csproj SamSync.FlexeraCases/
RUN dotnet restore SamSync.FlexeraCases/SamSync.FlexeraCases.csproj -r linux-x64

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Connectors/ SamSyncOrbit.Connectors/
COPY SamSync.FlexeraCases/ SamSync.FlexeraCases/
RUN dotnet publish SamSync.FlexeraCases/SamSync.FlexeraCases.csproj -c Release -r linux-x64 --no-self-contained -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0-noble@sha256:3060a8127b75c80630db14cd7387cab7edab7dd8f51468baf37e03f7aceda7f8 AS runtime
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
