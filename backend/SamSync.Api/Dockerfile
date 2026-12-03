FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj SamSyncOrbit.SharedData/
COPY SamSync.Api/SamSync.Api.csproj SamSync.Api/
RUN dotnet restore SamSync.Api/SamSync.Api.csproj

COPY SamSyncOrbit.SharedData/ SamSyncOrbit.SharedData/
COPY SamSync.Api/ SamSync.Api/
RUN dotnet publish SamSync.Api/SamSync.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER app

ENTRYPOINT ["dotnet", "SamSync.Api.dll"]
