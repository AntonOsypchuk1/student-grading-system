# Student Grading System

**Student Grading System** — платформа для автоматизованого аналізу студентських письмових робіт із використанням AI.

---

## Структура репозиторію

```text
.
├── src/
│   ├── ClientApp/ # React + Vite, npm package sgs.webapp
│   ├── Academic/
│   │   ├── SGS.Academic.Api/ # SGS.Academic.Api.csproj, REST API
│   │   ├── SGS.Academic.Application/ # SGS.Academic.Application.csproj
│   │   ├── SGS.Academic.Domain/ # SGS.Academic.Domain.csproj
│   │   └── SGS.Academic.Persistence/ # SGS.Academic.Persistence.csproj, EF Core
│   ├── DocumentProcessing/
│   │   ├── SGS.DocumentProcessing.Core/ # SGS.DocumentProcessing.Core.csproj, обробка документів
│   │   ├── SGS.DocumentProcessing.Contracts/ # Контракти gRPC
│   │   ├── SGS.DocumentProcessing.Client/ # Потокова передача файлів та клієнт обробки
│   │   └── SGS.DocumentProcessing.Service/ # gRPC, приватне сховище, знімки PDF
│   ├── SemanticAnalysis/
│   │   ├── SGS.SemanticAnalysis.Service/ # SGS.SemanticAnalysis.Service.csproj, gRPC та YAML-промпти
│   │   ├── SGS.SemanticAnalysis.Core/ # Оцінювання, докази, ризик та модельні адаптери
│   │   ├── SGS.SemanticAnalysis.Client/ # gRPC-клієнт
│   │   └── SGS.SemanticAnalysis.Contracts/ # Спільні protobuf-контракти
│   ├── Experiments/
│   │   └── SGS.Experiments.Cli/ # SGS.Experiments.Cli.csproj, CLI та артефакти досліджень
│   └── Shared/
│       ├── SGS.Evidence/ # Формат і фрагменти доказів
│       └── SGS.Grading/ # Сумісність стратегій оцінювання та експериментів
├── tests/
│   ├── SGS.IntegrationTests/
│   ├── SGS.ServicesTests/
│   ├── SGS.SemanticAnalysisTests/
│   └── SGS.DocumentProcessingTests/
├── SGS.sln
├── Directory.Packages.props
├── compose.yaml
└── docs/
```

Назви .NET-проєктів та збірок відповідають каталогам. Для сумісності
існуючі C# namespaces і RootNamespace збережено; їх уточнення відбуватиметься
під час виділення сервісних меж. Історичні шляхи в матеріалах досліджень
збережено для відтворюваності.
---

## Локальне розгортання в Docker

Для повного локального запуску (ClientApp, Academic API, DocumentProcessing,
SemanticAnalysis і PostgreSQL) див. [інструкцію з розгортання](docs/architecture/local-deployment.md).
Використовуйте окремі тестові томи та БД, а не наявне сховище з попередньої версії.

## Початок роботи

### 1. Передумови

- [.NET 9 SDK](https://dotnet.microsoft.com/download)
- [Node.js 18+ & npm](https://nodejs.org/)
- [PostgreSQL 14+](https://www.postgresql.org/download/)
- Для роботи AI модуля [AzureOpenAI](https://ai.azure.com/) (або будь-який інший ресурс), чи локально розгортати AI модель (наприклад, [Ollama](https://ollama.com/search))
- Приватне дискове сховище сервісу DocumentProcessing

### 2. Клонування

```bash
git clone https://git.ztu.edu.ua/ipz/2021-2025/ipz-21-3/anton-osypchuk/student-grading-system.git
cd student-grading-system
```

### 3. Серверна частина
Встановіть рядки підключення та ключі у `src/Academic/SGS.Academic.Api/appsettings.json` і локальних налаштуваннях:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=sgs_db;Username=sgs;Password=secret"
  },
  "JwtSettings": {
    "Secret": "<your-jwt-secret>",
    "Issuer": "SGSServer",
    "Audience": "SGSClient",
    "ExpirationMinutes": 15,
    "RefreshTokenExpirationDays": 7
  },
  "Auth": {
    "Url": "grpc://localhost:5042",
    "ApiKey": "123"
  },
  "DocumentProcessingService": {
    "Url": "https://localhost:7096",
    "ApiKey": ""
  }
}
```
Також, не забудьте додати відповідні налаштування в оновлений gRPC сервіс SemanticAnalysis. Наразі тут використано авторизацію за допомогою Api Key, тому переконайтесь що в обох проєктах він однаковий:
```json
"SemanticKernelSettings": {
    "Endpoint": "<your-azure-endpoint>",
    "ApiKey": "<your-azure-key>",
    "DeploymentName": "gpt-4",
    "Language": "en"
},
"Auth": {
    "ApiKey": "123"
},
```

Виконайте міграції БД:

```bash
# З кореня репозиторію; перед database update перевірте рядок підключення.
dotnet ef migrations list --no-connect \
  --project src/Academic/SGS.Academic.Persistence/SGS.Academic.Persistence.csproj \
  --startup-project src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj
```

Після перевірки підключення застосуйте міграції командою `dotnet ef database update`
з тими самими параметрами `--project` та `--startup-project`.

Academic використовує тільки DocumentProcessing через gRPC. Для MVP створіть
нову базу даних і приватний каталог сервісу; не видаляйте стару базу або файли.
Наявні записи зі старими файловими ключами не підтримуються; міграцію даних
та Azure Blob Storage відкладено. Дослідницькі файли не переміщуються.

У спільному терміналі задайте конфігурацію перед запуском процесів:

```bash
export DocumentStorage__RootPath="$HOME/.sgs/document-storage"
export DocumentProcessingService__Url="https://localhost:7096"
export DocumentProcessingService__ApiKey="$(openssl rand -hex 32)"
dotnet dev-certs https --trust
# Запуск в окремому процесі; передайте йому ці змінні середовища.
Auth__ApiKey="$DocumentProcessingService__ApiKey" \
  dotnet run --project src/DocumentProcessing/SGS.DocumentProcessing.Service --launch-profile https
```

Ключі передавайте через змінні середовища або локальне сховище секретів;
не додавайте їх до Git. Зберігайте `DocumentStorage__RootPath` між запусками.

Запустіть API та gRPC сервіс окремо, з кореня репозиторію:
```bash
dotnet run --project src/Academic/SGS.Academic.Api/SGS.Academic.Api.csproj --launch-profile https
# В іншому терміналі:
dotnet run --project src/SemanticAnalysis/SGS.SemanticAnalysis.Service/SGS.SemanticAnalysis.Service.csproj --launch-profile https
```

За замовчуванням доступно на https://localhost:7248/api.

### 4. Клієнтська частина
З кореня репозиторію перейдіть до клієнтської папки та встановіть залежності:

```bash
cd src/ClientApp
npm ci
```

Запустіть Vite-сервер:

```bash
npm run dev
```

Відкрийте у браузері http://localhost:5173.

### 5. Дослідницький CLI

Конфігурація та відносні шляхи дослідницьких даних залишаються прив'язаними
до каталогу `src/Experiments/SGS.Experiments.Cli/`. Команди запускаються з кореня:

```bash
SMOKE_DIR="$(mktemp -d)"
dotnet run --project src/Experiments/SGS.Experiments.Cli/SGS.Experiments.Cli.csproj -- prepare \
  "$PWD/src/Experiments/SGS.Experiments.Cli/experiments/datasets/smoke-v1.json" \
  "$SMOKE_DIR/prepared.json" native
```

Перед перенесенням локальних даних зробіть приватну резервну копію старих
`SGS.Experiments/.env`, `experiments/prepared/`, `experiments/runs/` та
`experiments/private/`. Скопіюйте їх у відповідні відносні шляхи нового CLI,
не перезаписуючи наявні артефакти. Перевірте хеші заморожених файлів; за потреби
оновіть абсолютні шляхи у локальній конфігурації та змінних середовища
`SGS_FROZEN_PREPARED_PATH` і `SGS_FROZEN_RUN_PATH`. Не додавайте ці дані до Git.
Не запускайте платні `run`, `compare-input`, `compare-atomic` чи `recognize-visual`
лише для перевірки перенесення. Історичні команди в матеріалах досліджень
відтворюються на відповідній зафіксованій ревізії.

## Основні технології
Backend:
- ASP.NET Core Web API
- Entity Framework Core (Repository + Unit of Work)
- Microsoft Semantic Kernel (LLM-інтеграція)
- PostgreSQL
- JWT-автентифікація

Frontend:
- React + TypeScript
- Vite
- React Query (кешування)
- Axios (API-клієнт із перехоплювачами)
- Styled components

Тестування:
- xUnit + Moq (юніт-тести)
- WebApplicationFactory (інтеграційні тести)

Юніт-тести:
```bash
dotnet test tests/SGS.ServicesTests/SGS.ServicesTests.csproj
```

Інтеграційні тести:
```bash
dotnet test tests/SGS.IntegrationTests/SGS.IntegrationTests.csproj
```

Тести SemanticAnalysis модулю:
```bash
dotnet test tests/SGS.SemanticAnalysisTests/SGS.SemanticAnalysisTests.csproj
```

Ліцензія
[MIT © Осипчук Антон Олексійович](https://git.ztu.edu.ua/ipz/2021-2025/ipz-21-3/anton-osypchuk/student-grading-system/-/blob/0aaedaa2e4bc5825857a4c40e59de0013de5b946/LICENSE)
