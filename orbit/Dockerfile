# Packs the Azure version of ORBIT into a container: the pages and the service together. GitHub runs this (see orbit-build.yml), so nobody needs Docker on their PC
# By hand:  docker build -t orbit-new .            (add --build-arg DEMO=false to leave out the made-up customers)
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
ARG DEMO=true
WORKDIR /src
COPY . .
RUN dotnet publish src/Orbit.Web -c Release -o /out -p:Demo=$DEMO

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
# Not an administrator, so a break-in could do less
USER app
ENTRYPOINT ["dotnet", "Orbit.Web.dll"]
