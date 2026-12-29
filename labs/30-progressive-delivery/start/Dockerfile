# syntax=docker/dockerfile:1
# Explained line by line in Lab 24.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ ./
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish ShopFlow.Checkout -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
USER 1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "app.dll"]
