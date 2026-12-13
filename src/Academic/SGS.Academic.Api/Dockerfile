FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Directory.Packages.props", "./"]
COPY ["src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj", "src/Academic/SGS.Academic.Api/"]
COPY ["src/Academic/SGS.Academic.Application/SGS.Academic.Application.csproj", "src/Academic/SGS.Academic.Application/"]
COPY ["src/DocumentProcessing/SGS.DocumentProcessing.Core/SGS.DocumentProcessing.Core.csproj", "src/DocumentProcessing/SGS.DocumentProcessing.Core/"]
COPY ["src/DocumentProcessing/SGS.DocumentProcessing.Client/SGS.DocumentProcessing.Client.csproj", "src/DocumentProcessing/SGS.DocumentProcessing.Client/"]
COPY ["src/DocumentProcessing/SGS.DocumentProcessing.Contracts/SGS.DocumentProcessing.Contracts.csproj", "src/DocumentProcessing/SGS.DocumentProcessing.Contracts/"]
COPY ["src/DocumentProcessing/SGS.DocumentProcessing.Contracts/Protos/document_processing.proto", "src/DocumentProcessing/SGS.DocumentProcessing.Contracts/Protos/"]
COPY ["src/Shared/SGS.Evidence/SGS.Evidence.csproj", "src/Shared/SGS.Evidence/"]
COPY ["src/Academic/SGS.Academic.Persistence/SGS.Academic.Persistence.csproj", "src/Academic/SGS.Academic.Persistence/"]
COPY ["src/Academic/SGS.Academic.Domain/SGS.Academic.Domain.csproj", "src/Academic/SGS.Academic.Domain/"]
COPY ["src/SemanticAnalysis/SGS.SemanticAnalysis.Client/SGS.SemanticAnalysis.Client.csproj", "src/SemanticAnalysis/SGS.SemanticAnalysis.Client/"]
COPY ["src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/SGS.SemanticAnalysis.Contracts.csproj", "src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/"]
COPY ["src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/semantic_analysis.proto", "src/SemanticAnalysis/SGS.SemanticAnalysis.Contracts/Protos/"]
RUN dotnet restore "src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj"
COPY . .
WORKDIR "/src/src/Academic/SGS.Academic.Api"
RUN dotnet build "SGS.Academic.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "SGS.Academic.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "SGS.Academic.Api.dll"]
