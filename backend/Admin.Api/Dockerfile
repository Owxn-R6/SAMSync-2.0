FROM public.ecr.aws/docker/library/node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33 AS frontend-build
WORKDIR /frontend
COPY admin-frontend/package.json admin-frontend/package-lock.json* ./
RUN npm ci
COPY admin-frontend/ ./
# Read at build time for the script list in the docs (db-scripts-plugin.ts)
COPY db/*.sql /db/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS api-build
ARG TARGETARCH=amd64
WORKDIR /src
COPY backend/SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Auth/SamSyncOrbit.Auth.csproj backend/SamSyncOrbit.Auth/
COPY backend/SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj backend/SamSyncOrbit.Connectors/
COPY backend/SamSyncOrbit.Documents/SamSyncOrbit.Documents.csproj backend/SamSyncOrbit.Documents/
COPY backend/Admin.Api/Admin.Api.csproj backend/Admin.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet restore backend/Admin.Api/Admin.Api.csproj -r "$RID"

COPY backend/SamSyncOrbit.SharedData/ backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Auth/ backend/SamSyncOrbit.Auth/
COPY backend/SamSyncOrbit.Connectors/ backend/SamSyncOrbit.Connectors/
COPY backend/SamSyncOrbit.Documents/ backend/SamSyncOrbit.Documents/
COPY backend/Admin.Api/ backend/Admin.Api/
# Import (#403) compiles SAMSync's own validation rules in (see Admin.Api.csproj), so copy just those files.
COPY backend/SamSync.Api/Models/Entities.cs backend/SamSync.Api/Models/AccountFieldOptions.cs backend/SamSync.Api/Models/
COPY backend/SamSync.Api/Data/AccountItemValidation.cs backend/SamSync.Api/Data/HotCustomerRules.cs backend/SamSync.Api/Data/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet publish backend/Admin.Api/Admin.Api.csproj -c Release -r "$RID" --no-self-contained -o /app/publish /p:UseAppHost=false /p:PublishReadyToRun=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=api-build /app/publish ./
COPY --from=frontend-build /frontend/dist ./wwwroot
USER app

ENTRYPOINT ["dotnet", "Admin.Api.dll"]
