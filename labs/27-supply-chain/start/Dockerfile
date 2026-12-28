# syntax=docker/dockerfile:1
# One Dockerfile for both services. Explained line by line in Lab 24.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SERVICE COMMIT
WORKDIR /src
COPY src/ ./
RUN --mount=type=cache,target=/root/.nuget/packages project=$(ls -d ShopFlow.* | grep -i "\.$SERVICE$") && \
    dotnet publish $project -c Release -o /app -p:UseAppHost=false -p:SourceRevisionId=$COMMIT && mv /app/$project.dll /app/app.dll && \
    mv /app/$project.deps.json /app/app.deps.json && mv /app/$project.runtimeconfig.json /app/app.runtimeconfig.json

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
ARG SERVICE COMMIT
LABEL org.opencontainers.image.title=$SERVICE org.opencontainers.image.revision=$COMMIT
WORKDIR /app
COPY --from=build /app .
USER 1654
EXPOSE 8080
ENTRYPOINT ["dotnet", "app.dll"]
