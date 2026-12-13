FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY Directory.Packages.props ./
COPY src/Shared/SGS.Evidence/SGS.Evidence.csproj src/Shared/SGS.Evidence/
COPY src/Shared/SGS.Grading/SGS.Grading.csproj src/Shared/SGS.Grading/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Service/SGS.SemanticAnalysis.Service.csproj src/SemanticAnalysis/SGS.SemanticAnalysis.Service/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Core/SGS.SemanticAnalysis.Core.csproj src/SemanticAnalysis/SGS.SemanticAnalysis.Core/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/SGS.SemanticAnalysis.Contracts.csproj src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/ src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/
RUN dotnet restore src/SemanticAnalysis/SGS.SemanticAnalysis.Service/SGS.SemanticAnalysis.Service.csproj
COPY src/Shared/SGS.Evidence/ src/Shared/SGS.Evidence/
COPY src/Shared/SGS.Grading/ src/Shared/SGS.Grading/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Service/ src/SemanticAnalysis/SGS.SemanticAnalysis.Service/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Core/ src/SemanticAnalysis/SGS.SemanticAnalysis.Core/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/ src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/
RUN dotnet publish src/SemanticAnalysis/SGS.SemanticAnalysis.Service/SGS.SemanticAnalysis.Service.csproj \
    -c Release --no-restore -o /app/publish /p:UseAppHost=false \
    && test "$(find /app/publish/Prompts -name '*.prompt.yaml' | wc -l)" -eq 7

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish/ ./
USER $APP_UID
EXPOSE 8080 8443
ENTRYPOINT ["dotnet", "SGS.SemanticAnalysis.Service.dll"]
