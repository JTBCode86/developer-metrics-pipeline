FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY *.sln ./
COPY src/ ./src/

RUN dotnet restore "src/services/DataLake/DataLake.csproj"

RUN dotnet publish "src/services/DataLake/DataLake.csproj" -c Release -o /out

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /out .
ENTRYPOINT ["dotnet", "DataLake.dll"]
