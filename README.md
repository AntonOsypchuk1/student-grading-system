# Student Grading System

**Student Grading System** — платформа для автоматизованого аналізу студентських письмових робіт із використанням AI.

---

## Структура репозиторію

```text
.
├── src/
│   └── ClientApp/ # React + Vite, npm package sgs.webapp
├── SGS.API/ # ASP.NET Core REST API
├── SGS.Application/ # Бізнес-логіка та оркестрація
├── SGS.Domain/ # Доменні сутності
├── SGS.DbContext/ # EF Core, репозиторії та міграції
├── SGS.DocumentProcessing/ # Обробка документів
├── SGS.Grading/ # Спільний протокол доказів та оцінювання
├── SGS.SemanticAnalysis.Client/ # gRPC-клієнт
├── SemanticAnalysis.Service/ # gRPC-сервіс та YAML-промпти
├── SGS.Experiments/ # CLI для досліджень
├── SGS.IntegrationTests/
├── SGS.ServicesTests/
├── SGS.SemanticAnalysisTests/
├── SGS.sln
├── Directory.Packages.props
├── compose.yaml
└── docs/
```

Під час GE06.3A проєкти переміщуються поступово. Історичні шляхи в
матеріалах досліджень збережено для відтворюваності.
---

## Початок роботи

### 1. Передумови

- [.NET 9 SDK](https://dotnet.microsoft.com/download)
- [Node.js 18+ & npm](https://nodejs.org/)
- [PostgreSQL 14+](https://www.postgresql.org/download/)
- Для роботи AI модуля [AzureOpenAI](https://ai.azure.com/) (або будь-який інший ресурс), чи локально розгортати AI модель (наприклад, [Ollama](https://ollama.com/search))
- (опціонально) Azure Blob Storage або локальний диск

### 2. Клонування

```bash
git clone https://git.ztu.edu.ua/ipz/2021-2025/ipz-21-3/anton-osypchuk/student-grading-system.git
cd student-grading-system
```

### 3. Серверна частина
Встановіть рядки підключення та ключі у Server/appsettings.json і appsettings.Development.json:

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
  "Storage": {
    "Provider": "Disk",
    "BasePath": "<path-to-store-files>"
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
cd SGS.Infrastructure/
dotnet ef database update
```

Запустіть API основного проекту та gRPC сервісу (окремо):
```bash
dotnet run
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
cd Tests/SGS.ServicesTests/
dotnet test
```

Інтеграційні тести:
```bash
cd Tests/SGS.IntegrationTests/
dotnet test
```

Тести SemanticAnalysis модулю:
```bash
cd Tests/SGS.SemanticAnalysisTests/
dotnet test
```

Ліцензія
[MIT © Осипчук Антон Олексійович](https://git.ztu.edu.ua/ipz/2021-2025/ipz-21-3/anton-osypchuk/student-grading-system/-/blob/0aaedaa2e4bc5825857a4c40e59de0013de5b946/LICENSE)
