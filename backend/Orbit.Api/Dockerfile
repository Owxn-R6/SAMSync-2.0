FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG TARGETARCH=amd64
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Documents/SamSyncOrbit.Documents.csproj SamSyncOrbit.Documents/
COPY Orbit.Api/Orbit.Api.csproj Orbit.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet restore Orbit.Api/Orbit.Api.csproj -r "$RID"

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Documents/ SamSyncOrbit.Documents/
COPY Orbit.Api/ Orbit.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet publish Orbit.Api/Orbit.Api.csproj -c Release -r "$RID" --no-self-contained -o /app/publish /p:UseAppHost=false /p:PublishReadyToRun=true

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "Orbit.Api.dll"]
