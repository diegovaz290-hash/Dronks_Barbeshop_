# Imagem de produção da Dronks Barbeshop (API + site + painel admin)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Dronks.Api/Dronks.Api.csproj Dronks.Api/
RUN dotnet restore Dronks.Api/Dronks.Api.csproj
COPY Dronks.Api/ Dronks.Api/
RUN dotnet publish Dronks.Api/Dronks.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV BehindProxy=true
# Fotos e logotipo enviados pelo painel: monte um volume persistente nesta pasta.
RUN mkdir -p /app/wwwroot/uploads
EXPOSE 8080
# A plataforma informa a porta em $PORT; sem ela, usa 8080.
CMD ["sh","-c","Urls=http://0.0.0.0:${PORT:-8080} exec dotnet Dronks.Api.dll"]
