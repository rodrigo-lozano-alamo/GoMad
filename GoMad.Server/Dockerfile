# Imagen del servidor de GoMad para la nube (Google Cloud Run, Azure Container Apps, Render, Fly.io…).
# Construir desde la carpeta raíz del repositorio:
#   docker build -f GoMad.Server/Dockerfile -t gomad-servidor .
# Probar en el PC:
#   docker run -p 8080:8080 -e PORT=8080 gomad-servidor
# Ver docs/NUBE.md para el despliegue completo.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GoMad.Server/GoMad.Server.csproj GoMad.Server/
RUN dotnet restore GoMad.Server/GoMad.Server.csproj
COPY GoMad.Server/ GoMad.Server/
RUN dotnet publish GoMad.Server/GoMad.Server.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Sin permisos de administrador dentro del contenedor.
USER $APP_UID
ENV ASPNETCORE_ENVIRONMENT=Production \
    PORT=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "GoMad.Server.dll"]
