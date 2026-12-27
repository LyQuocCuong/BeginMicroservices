# TODO Lab 24 (1): the image that the scanner refused. Make it small, without root, without the SDK and without the token.
FROM mcr.microsoft.com/dotnet/sdk:10.0.100
ARG FEED_TOKEN
WORKDIR /src
COPY . .
RUN dotnet publish src/ShopFlow.Catalog -c Release -o /app
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
CMD dotnet ShopFlow.Catalog.dll
