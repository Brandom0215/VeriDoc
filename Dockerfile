# =============================================================================
# VeriDoc API — Multi-stage Dockerfile (.NET 10)
# Permite compilar y ejecutar Veridoc.API en un entorno limpio reproducible.
# =============================================================================

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copiar únicamente el archivo de proyecto primero para aprovechar la caché de capas
COPY Veridoc.API/Veridoc.API.csproj Veridoc.API/
RUN dotnet restore Veridoc.API/Veridoc.API.csproj

# Copiar el código fuente de la API y publicar en configuración Release
COPY Veridoc.API/ Veridoc.API/
RUN dotnet publish Veridoc.API/Veridoc.API.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# Imagen final liviana de ejecución (usuario no-root)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .

USER $APP_UID
ENTRYPOINT ["dotnet", "Veridoc.API.dll"]
