FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/Lab.Contracts/Lab.Contracts.csproj src/Lab.Contracts/
COPY src/Lab.Worker/Lab.Worker.csproj src/Lab.Worker/
RUN dotnet restore src/Lab.Worker/Lab.Worker.csproj

COPY src/Lab.Contracts/ src/Lab.Contracts/
COPY src/Lab.Worker/ src/Lab.Worker/
RUN dotnet publish src/Lab.Worker/Lab.Worker.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Lab.Worker.dll"]
