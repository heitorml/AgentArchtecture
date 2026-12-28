FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/AgentArchtecture.Api/AgentArchtecture.Api.csproj src/AgentArchtecture.Api/
COPY src/AgentArchtecture.Core/AgentArchtecture.Core.csproj src/AgentArchtecture.Core/
RUN dotnet restore src/AgentArchtecture.Api/AgentArchtecture.Api.csproj
COPY src/ src/
RUN dotnet publish src/AgentArchtecture.Api/AgentArchtecture.Api.csproj -c Release -o /app --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "AgentArchtecture.Api.dll"]
