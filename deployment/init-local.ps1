$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot 'local'
if (Test-Path $target) {
    throw 'deployment/local already exists. Reuse it to preserve database credentials.'
}

$openssl = (Get-Command openssl.exe -ErrorAction SilentlyContinue).Source
if (!$openssl) {
    $openssl = "$env:ProgramFiles\Git\usr\bin\openssl.exe"
    if (!(Test-Path $openssl)) {
        throw 'Install OpenSSL and add it to PATH, or install Git for Windows.'
    }
}
function Invoke-OpenSsl {
    & $openssl @args
    if ($LASTEXITCODE) { throw "OpenSSL $($args[0]) failed ($LASTEXITCODE)." }
}

$staging = Join-Path $PSScriptRoot ('.local-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    # Restrict generated secrets to the current Windows user.
    $acl = Get-Acl -LiteralPath $staging
    $acl.SetAccessRuleProtection($true, $false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        [Security.Principal.WindowsIdentity]::GetCurrent().User, 'FullControl',
        'ContainerInherit, ObjectInherit', 'None', 'Allow'))
    Set-Acl -LiteralPath $staging -AclObject $acl
    Push-Location $staging
    try {
        @'
[req]
prompt = no
distinguished_name = dn
x509_extensions = ca_ext
[dn]
CN = SGS local development CA
[ca_ext]
basicConstraints = critical, CA:true, pathlen:0
keyUsage = critical, keyCertSign, cRLSign
subjectKeyIdentifier = hash
'@ | Set-Content ca.cnf -Encoding ascii
        Invoke-OpenSsl req -new -x509 -newkey rsa:3072 -nodes -days 730 -sha256 `
            -config ca.cnf -keyout ca.key -out ca.crt

        foreach ($name in 'academic-api', 'document-processing', 'semantic-analysis', 'frontend') {
            $san = if ($name -eq 'frontend') { 'DNS:localhost,IP:127.0.0.1' } else { "DNS:$name" }
            Invoke-OpenSsl req -new -newkey rsa:2048 -nodes -sha256 -subj "/CN=$name" `
                -config ca.cnf -keyout "$name.key" -out "$name.csr"
            @"
basicConstraints=critical,CA:false
keyUsage=critical,digitalSignature,keyEncipherment
extendedKeyUsage=serverAuth
subjectAltName=$san
"@ | Set-Content leaf.cnf -Encoding ascii
            Invoke-OpenSsl x509 -req -in "$name.csr" -CA ca.crt -CAkey ca.key -CAcreateserial `
                -days 365 -sha256 -extfile leaf.cnf -out "$name.crt"
            Invoke-OpenSsl verify -CAfile ca.crt "$name.crt"
            Remove-Item -LiteralPath "$name.csr"
        }
        Remove-Item -LiteralPath ca.key, ca.cnf, leaf.cnf, ca.srl
        @"
SGS_DB_NAME=sgs_mvp
SGS_DB_USER=sgs
SGS_DB_PASSWORD=$(Invoke-OpenSsl rand -hex 32)
SGS_JWT_SECRET=$(Invoke-OpenSsl rand -hex 32)
SGS_DOCUMENT_API_KEY=$(Invoke-OpenSsl rand -hex 32)
SGS_SEMANTIC_API_KEY=$(Invoke-OpenSsl rand -hex 32)
SGS_HTTPS_PORT=8443
SGS_MODEL_PROVIDER=OpenRouter
SGS_MODEL_LANGUAGE=en
SGS_OPENROUTER_MODEL=
SGS_OPENROUTER_API_KEY=
SGS_OPENROUTER_MAX_TOKENS=8000
SGS_OPENAI_MODEL=
SGS_OPENAI_API_KEY=
SGS_AZURE_OPENAI_MODEL=
SGS_AZURE_OPENAI_API_KEY=
SGS_AZURE_OPENAI_ENDPOINT=

# Atomic grading stays disabled until a model and provider are configured.
SGS_ATOMIC_EVALUATION_ENABLED=false
SGS_ATOMIC_MODEL_PROVIDER=
SGS_ATOMIC_REVIEW_BUDGET=3

# Document processing and optional visual recognition.
SGS_DOCUMENT_OCR_LANGUAGES=eng
SGS_DOCUMENT_DIAGRAM_RECOGNITION_ENABLED=false
SGS_DOCUMENT_VISUAL_RECOGNITION_ENABLED=false
SGS_DOCUMENT_VISUAL_RECOGNITION_LANGUAGE=en
SGS_DOCUMENT_VISUAL_RECOGNITION_MODEL=openai/gpt-4.1-mini
SGS_DOCUMENT_VISUAL_RECOGNITION_PROVIDER=openai
SGS_DOCUMENT_VISUAL_RECOGNITION_MAX_REQUESTS=8
# Leave blank to reuse SGS_OPENROUTER_API_KEY.
SGS_DOCUMENT_VISUAL_RECOGNITION_API_KEY=
# Optional cache path inside the document-processing container in development.
SGS_DOCUMENT_VISUAL_EVIDENCE_CACHE_PATH=
"@ | Set-Content compose.env -Encoding ascii
    } finally {
        Pop-Location
    }
    [IO.Directory]::Move($staging, $target)
    Write-Host 'Created deployment/local/compose.env and local TLS certificates.'
} finally {
    if (Test-Path -LiteralPath $staging) {
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
}
