FROM public.ecr.aws/docker/library/node:22-alpine AS frontend-build
WORKDIR /frontend
COPY admin-frontend/package.json admin-frontend/package-lock.json* ./
RUN npm ci
COPY admin-frontend/ ./
# Read at build time for the script list in the docs (db-scripts-plugin.ts)
COPY db/*.sql /db/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
ARG TARGETARCH=amd64
WORKDIR /src
COPY backend/SamSyncOrbit.SharedData/SamSyncOrbit.SharedData.csproj backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Connectors/SamSyncOrbit.Connectors.csproj backend/SamSyncOrbit.Connectors/
COPY backend/SamSyncOrbit.Documents/SamSyncOrbit.Documents.csproj backend/SamSyncOrbit.Documents/
COPY backend/Admin.Api/Admin.Api.csproj backend/Admin.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet restore backend/Admin.Api/Admin.Api.csproj -r "$RID"

COPY backend/SamSyncOrbit.SharedData/ backend/SamSyncOrbit.SharedData/
COPY backend/SamSyncOrbit.Connectors/ backend/SamSyncOrbit.Connectors/
COPY backend/SamSyncOrbit.Documents/ backend/SamSyncOrbit.Documents/
COPY backend/Admin.Api/ backend/Admin.Api/
RUN RID=$([ "$TARGETARCH" = "arm64" ] && echo "linux-arm64" || echo "linux-x64") && \
    dotnet publish backend/Admin.Api/Admin.Api.csproj -c Release -r "$RID" --no-self-contained -o /app/publish /p:UseAppHost=false /p:PublishReadyToRun=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=api-build /app/publish ./
COPY --from=frontend-build /frontend/dist ./wwwroot
USER app

ENTRYPOINT ["dotnet", "Admin.Api.dll"]
