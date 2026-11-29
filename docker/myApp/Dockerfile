FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /app
COPY . ./
RUN dotnet restore Src/Host/MyApp.Host.Api/MyApp.Host.Api.csproj \
    && dotnet publish -o out -c Release Src/Host/MyApp.Host.Api/MyApp.Host.Api.csproj

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build --chown=app:app /app/out .
COPY --chown=app:app --chmod=755 docker/myApp/entrypoint.sh /entrypoint.sh

EXPOSE 8080

USER app
ENTRYPOINT ["/entrypoint.sh"]