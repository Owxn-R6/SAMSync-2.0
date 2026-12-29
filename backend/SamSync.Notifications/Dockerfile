FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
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

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Notifications.dll"]
