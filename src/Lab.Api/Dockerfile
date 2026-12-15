# ---------- Estágio 1: build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copia só os .csproj primeiro (cache de camadas)
COPY src/Lab.Contracts/Lab.Contracts.csproj src/Lab.Contracts/
COPY src/Lab.Data/Lab.Data.csproj src/Lab.Data/
COPY src/Lab.Api/Lab.Api.csproj src/Lab.Api/
RUN dotnet restore src/Lab.Api/Lab.Api.csproj

# Agora copia o código e publica
COPY src/Lab.Contracts/ src/Lab.Contracts/
COPY src/Lab.Api/ src/Lab.Api/
COPY src/Lab.Data/ src/Lab.Data/
RUN dotnet publish src/Lab.Api/Lab.Api.csproj -c Release -o /app/publish
# ---------- Estágio 2: runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet", "Lab.Api.dll"]

