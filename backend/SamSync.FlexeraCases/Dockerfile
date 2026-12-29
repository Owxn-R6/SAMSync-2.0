# Flexera Community case job (an Azure Container Apps scheduled Job, every 30 minutes).
# Build from backend/:  docker build -f SamSync.FlexeraCases/Dockerfile .
# It needs Chromium, so it is its own image: the automation engine image stays browser-free.
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj SamSyncOrbit.Connectors/
COPY SamSync.FlexeraCases/SamSync.FlexeraCases.csproj SamSync.FlexeraCases/
RUN dotnet restore SamSync.FlexeraCases/SamSync.FlexeraCases.csproj -r linux-x64

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Connectors/ SamSyncOrbit.Connectors/
COPY SamSync.FlexeraCases/ SamSync.FlexeraCases/
RUN dotnet publish SamSync.FlexeraCases/SamSync.FlexeraCases.csproj -c Release -r linux-x64 --no-self-contained -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:11.0-resolute@sha256:1799541dc189be2b0f17890bfa9900572769342657518de4d0fc2ceba36e76c1 AS runtime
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
