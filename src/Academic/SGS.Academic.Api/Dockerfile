FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY Directory.Packages.props ./
COPY src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj src/Academic/SGS.Academic.Api/
COPY src/Academic/SGS.Academic.Application/SGS.Academic.Application.csproj src/Academic/SGS.Academic.Application/
COPY src/Academic/SGS.Academic.Persistence/SGS.Academic.Persistence.csproj src/Academic/SGS.Academic.Persistence/
COPY src/Academic/SGS.Academic.Domain/SGS.Academic.Domain.csproj src/Academic/SGS.Academic.Domain/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Client/SGS.DocumentProcessing.Client.csproj src/DocumentProcessing/SGS.DocumentProcessing.Client/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Contracts/SGS.DocumentProcessing.Contracts.csproj src/DocumentProcessing/SGS.DocumentProcessing.Contracts/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Contracts/Protos/ src/DocumentProcessing/SGS.DocumentProcessing.Contracts/Protos/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Client/SGS.SemanticAnalysis.Client.csproj src/SemanticAnalysis/SGS.SemanticAnalysis.Client/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/SGS.SemanticAnalysis.Contracts.csproj src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/ src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/
RUN dotnet restore src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj
COPY src/Academic/ src/Academic/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Client/ src/DocumentProcessing/SGS.DocumentProcessing.Client/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Contracts/ src/DocumentProcessing/SGS.DocumentProcessing.Contracts/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Client/ src/SemanticAnalysis/SGS.SemanticAnalysis.Client/
COPY src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/ src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/
# The existing API project links the root .dockerignore as a content item.
# Docker excludes that file from COPY, so supply the non-runtime linked item.
RUN touch .dockerignore && dotnet publish src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj \
    -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish/ ./
USER $APP_UID
EXPOSE 8443
ENTRYPOINT ["dotnet", "SGS.Academic.Api.dll"]
