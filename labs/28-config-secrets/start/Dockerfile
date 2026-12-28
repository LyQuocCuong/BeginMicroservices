# syntax=docker/dockerfile:1
# One Dockerfile for both services. Explained line by line in Lab 24. There is no secret in it, and no build argument for one.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SERVICE
WORKDIR /src
COPY src/ ./
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish ShopFlow.$SERVICE -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
USER 1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "app.dll"]
