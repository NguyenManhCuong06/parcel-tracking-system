FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/Shared/Shared.csproj", "src/Shared/"]
COPY ["src/Operator.Client/Operator.Client.csproj", "src/Operator.Client/"]
RUN dotnet restore "src/Operator.Client/Operator.Client.csproj"

COPY . .
RUN dotnet build "src/Operator.Client/Operator.Client.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "src/Operator.Client/Operator.Client.csproj" -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Operator.Client.dll"]