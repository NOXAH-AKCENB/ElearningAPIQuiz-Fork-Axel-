# API SmartLearn — image de production
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ElearningAPI.csproj ./
RUN dotnet restore ElearningAPI.csproj
COPY . .
RUN dotnet publish ElearningAPI.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out ./
# Fichiers déposés (PDF, avatars) et base SQLite : montés en volumes par docker compose.
RUN mkdir -p /app/Uploads /data
ENV ASPNETCORE_ENVIRONMENT=Production \
    Database__Provider=Sqlite \
    Database__MigrateOnStartup=true \
    ConnectionStrings__DefaultConnection="Data Source=/data/smartlearn.db" \
    ReverseProxy__TrustForwardedHeaders=true
EXPOSE 5000
ENTRYPOINT ["dotnet", "ElearningAPI.dll"]
