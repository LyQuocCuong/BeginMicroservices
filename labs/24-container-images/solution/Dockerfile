# syntax=docker/dockerfile:1
# The base image is an argument, so one file builds every variant of the comparison table.
ARG RUNTIME=mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# 1. Only the files that decide which packages are needed. Changing C# code does not change them, so this layer stays cached.
COPY src/nuget.config src/Directory.Build.props src/Directory.Packages.props ./
COPY src/ShopFlow.Catalog/ShopFlow.Catalog.csproj ShopFlow.Catalog/
# The token exists only while this command runs. It is in no layer and not in the history.
RUN --mount=type=secret,id=feed_token,env=FEED_TOKEN \
    dotnet restore ShopFlow.Catalog
# 2. The code, which changes every day.
COPY src/ ./
RUN dotnet publish ShopFlow.Catalog -c Release --no-restore -o /app -p:UseAppHost=false

# 3. The image that goes to production: runtime and app. SDK, sources and package cache stay behind.
FROM ${RUNTIME}
WORKDIR /app
COPY --from=build /app .
# A number, not a name: Kubernetes can only check "runAsNonRoot" with a number. 1654 is the user "app" of the .NET images.
USER 1654
EXPOSE 8080
# Exec form: dotnet is process 1 and gets SIGTERM itself.
ENTRYPOINT ["dotnet", "ShopFlow.Catalog.dll"]
