# Packs the Azure version of ORBIT into a container: the pages and the service together. GitHub runs this (see orbit-build.yml), so nobody needs Docker on their PC
# By hand:  docker build -t orbit-new .            (add --build-arg DEMO=false to leave out the made-up customers)
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
ARG DEMO=true
WORKDIR /src
COPY . .
RUN dotnet publish src/Orbit.Web -c Release -o /out -p:Demo=$DEMO

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
# Not an administrator, so a break-in could do less
USER app
ENTRYPOINT ["dotnet", "Orbit.Web.dll"]
