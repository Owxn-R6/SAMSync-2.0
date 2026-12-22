FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
ARG TARGETARCH=amd64
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Documents/SamSyncOrbit.Documents.csproj SamSyncOrbit.Documents/
COPY SamSync.Api/SamSync.Api.csproj SamSync.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet restore SamSync.Api/SamSync.Api.csproj -r "$RID"

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Documents/ SamSyncOrbit.Documents/
COPY SamSync.Api/ SamSync.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet publish SamSync.Api/SamSync.Api.csproj -c Release -r "$RID" --no-self-contained -o /app/publish /p:UseAppHost=false /p:PublishReadyToRun=true

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Api.dll"]
