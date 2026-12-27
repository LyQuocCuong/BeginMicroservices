# syntax=docker/dockerfile:1
# Explained line by line in Lab 24.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Directory.Build.props src/Directory.Packages.props ./
COPY src/ShopFlow.Ordering/ShopFlow.Ordering.csproj ShopFlow.Ordering/
RUN dotnet restore ShopFlow.Ordering
COPY src/ ./
RUN dotnet publish ShopFlow.Ordering -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
USER 1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "ShopFlow.Ordering.dll"]
