# Estágio de Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY *.sln ./
COPY src/ ./src/

RUN dotnet restore "src/services/Aggregator/Aggregator.csproj"

RUN dotnet publish "src/services/Aggregator/Aggregator.csproj" -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "Aggregator.dll"]