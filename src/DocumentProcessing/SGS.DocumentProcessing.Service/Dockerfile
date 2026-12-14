FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY Directory.Packages.props ./
COPY src/Shared/SGS.Evidence/SGS.Evidence.csproj src/Shared/SGS.Evidence/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Service/SGS.DocumentProcessing.Service.csproj src/DocumentProcessing/SGS.DocumentProcessing.Service/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Core/SGS.DocumentProcessing.Core.csproj src/DocumentProcessing/SGS.DocumentProcessing.Core/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Contracts/SGS.DocumentProcessing.Contracts.csproj src/DocumentProcessing/SGS.DocumentProcessing.Contracts/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Contracts/Protos/ src/DocumentProcessing/SGS.DocumentProcessing.Contracts/Protos/
RUN dotnet restore src/DocumentProcessing/SGS.DocumentProcessing.Service/SGS.DocumentProcessing.Service.csproj
COPY src/Shared/SGS.Evidence/ src/Shared/SGS.Evidence/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Service/ src/DocumentProcessing/SGS.DocumentProcessing.Service/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Core/ src/DocumentProcessing/SGS.DocumentProcessing.Core/
COPY src/DocumentProcessing/SGS.DocumentProcessing.Contracts/ src/DocumentProcessing/SGS.DocumentProcessing.Contracts/
RUN dotnet publish src/DocumentProcessing/SGS.DocumentProcessing.Service/SGS.DocumentProcessing.Service.csproj \
    -c Release --no-restore -o /app/publish /p:UseAppHost=false \
    && test -s /app/publish/tessdata/eng.traineddata \
    && test -s /app/publish/tessdata/ukr.traineddata

# Match the previously tested Debian 13 / Tesseract 5.5 environment.
# The native OpenCV runtime in the project is linux-x64 only.
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS dotnet-runtime
FROM debian:13-slim AS final
RUN test "$(dpkg --print-architecture)" = amd64 \
    && apt-get update \
    && apt-get install -y --no-install-recommends \
        ca-certificates curl libgcc-s1 libstdc++6 libicu76 libssl3t64 \
        libgssapi-krb5-2 zlib1g tzdata libtesseract5 libleptonica6 \
        libgomp1 libglib2.0-0t64 libgl1 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /opt/sgs/ocr-native/x64 \
    && test -e /usr/lib/x86_64-linux-gnu/libtesseract.so.5 \
    && test -e /usr/lib/x86_64-linux-gnu/libleptonica.so.6 \
    && ln -s /usr/lib/x86_64-linux-gnu/libtesseract.so.5 /opt/sgs/ocr-native/x64/libtesseract55.dll.so \
    && ln -s /usr/lib/x86_64-linux-gnu/libleptonica.so.6 /opt/sgs/ocr-native/x64/libleptonica-1.85.0.dll.so \
    && groupadd --gid 1654 app && useradd --uid 1654 --gid app --create-home app \
    && install -d -o app -g app /var/lib/sgs/documents \
    && install -o app -g app -m 600 /dev/null /var/lib/sgs/documents/.volume-owner
COPY --from=dotnet-runtime /usr/share/dotnet/ /usr/share/dotnet/
ENV DOTNET_ROOT=/usr/share/dotnet \
    PATH=/usr/share/dotnet:$PATH \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DocumentOcr__NativeLibraryDirectory=/opt/sgs/ocr-native \
    OMP_THREAD_LIMIT=1
WORKDIR /app
COPY --from=build /app/publish/ ./
RUN set -eu; \
    native=$(find /app -name libOpenCvSharpExtern.so -print -quit); \
    test -n "$native"; \
    ldd "$native" > /tmp/opencv-linkage.txt; \
    cat /tmp/opencv-linkage.txt; \
    if grep -q 'not found' /tmp/opencv-linkage.txt; then exit 1; fi; \
    rm /tmp/opencv-linkage.txt
USER 1654:1654
EXPOSE 8080 8443
ENTRYPOINT ["dotnet", "SGS.DocumentProcessing.Service.dll"]
