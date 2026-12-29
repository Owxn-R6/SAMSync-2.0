FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Auth/SamSyncOrbit.Auth.csproj SamSyncOrbit.Auth/
COPY SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj SamSyncOrbit.Connectors/
COPY SamSync.Notifications/SamSync.Notifications.csproj SamSync.Notifications/
RUN dotnet restore SamSync.Notifications/SamSync.Notifications.csproj

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSyncOrbit.Auth/ SamSyncOrbit.Auth/
COPY SamSyncOrbit.Connectors/ SamSyncOrbit.Connectors/
COPY SamSync.Notifications/ SamSync.Notifications/
RUN dotnet publish SamSync.Notifications/SamSync.Notifications.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Notifications.dll"]
