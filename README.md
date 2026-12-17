# Student Grading System (SGS)

SGS — програмний засіб оцінювання студентських робіт відкритого типу із застосуванням штучного інтелекту. Викладачі публікують рубрики оцінювання, студенти подають роботи у форматі PDF, а система формує попередню оцінку з посиланнями на докази в роботі. Остаточну оцінку затверджує та оприлюднює викладач.

**Тема кваліфікаційної роботи:** «Програмний засіб гібридного оцінювання студентських робіт відкритого типу із застосуванням штучного інтелекту та урахуванням ризику помилки».

Реалізований метод поєднує структуроване вилучення даних, оцінювання за атомарними вимогами рубрики, детерміноване нарахування балів, евристичне оцінювання ризику та обмежену адаптивну перевірку. Метод не передбачає автоматичного оприлюднення оцінок; показник ризику не є каліброваною ймовірністю помилки.

## Архітектура

| Компонент | Призначення |
| --- | --- |
| `src/ClientApp` | React 19, TypeScript, Vite; інтерфейси викладача і студента, HTTPS-шлюз |
| `src/Academic` | ASP.NET Core REST API, предметна область, EF Core і PostgreSQL, фонове оцінювання та затвердження оцінок |
| `src/DocumentProcessing` | gRPC-сервіс зберігання документів, вилучення даних із PDF, OCR, поділ на фрагменти та структуровані знімки |
| `src/SemanticAnalysis` | gRPC-сервіс оцінювання, промпти Semantic Kernel, перевірка доказів, нарахування балів та адаптивна перевірка |
| `src/Shared` | Спільні контракти представлення доказів і оцінювання |
| `src/Experiments` | Окремий дослідницький CLI, порівняння методів на зафіксованих вхідних даних та офлайн-аналіз |
| `tests` | Модульні, інтеграційні та сервісні тести серверної частини |

SGS працює як набір сервісів в одному репозиторії. Браузер взаємодіє з Academic через REST API, а Academic звертається до DocumentProcessing і SemanticAnalysis через gRPC.

```mermaid
flowchart LR
    User["Викладач або студент"] -->|HTTPS| Web
    subgraph SGS["Локальне середовище SGS"]
        Web["ClientApp · React і Nginx"] -->|HTTPS REST| Academic["Academic API і фоновий обробник"]
        Academic -->|EF Core| Database[("PostgreSQL 16")]
        Migration["Одноразові міграції"] --> Database
        Academic -->|HTTPS gRPC| Documents["DocumentProcessing"]
        Documents --> Storage[("Приватне сховище документів")]
        Academic -->|HTTPS gRPC| Analysis["SemanticAnalysis"]
    end
    Analysis -->|API моделі| Provider["Зовнішній провайдер"]
    CLI["Experiments CLI"] -. gRPC .-> Analysis
```

Nginx у контейнері `client-app` віддає вебінтерфейс і пересилає запити до Academic. У локальній конфігурації на хості доступний лише HTTPS-порт шлюзу. Контейнер міграцій завершує роботу після оновлення схеми бази даних. Дослідницький CLI запускається окремо від Compose.

Academic зберігає завдання, рубрики й оцінки. DocumentProcessing зберігає PDF-файли та структуровані знімки їхнього вмісту. SemanticAnalysis оцінює передані йому матеріали, а результат для перевірки зберігає Academic.

### Як проходить оцінювання

1. Викладач створює завдання й публікує рубрику. Студент входить у систему й подає PDF.
2. Викладач дозволяє запуск оцінювання. Фоновий обробник використовує зафіксовану версію рубрики, отримує докази з документа та передає їх до SemanticAnalysis.
3. Academic зберігає запропоновані бали й докази. Викладач перевіряє рішення за кожною вимогою, затверджує та публікує оцінку. Студент бачить оприлюднений результат.

## Локальний запуск

Потрібні Docker із Compose v2, OpenSSL та curl. Використовуйте нову базу даних і приватне сховище документів або наявну сумісну пару бази та сховища з віддаленим зберіганням файлів. Сервіс DocumentProcessing розрахований на `linux/amd64`. Виконуйте команди з кореня репозиторію.

### Windows (PowerShell 5.1 або новіша версія)

Запустіть Docker Desktop у режимі Linux-контейнерів. Скрипт шукає `openssl.exe` у `PATH`, а потім у стандартному каталозі Git for Windows (`C:\Program Files\Git\usr\bin`).

```powershell
# Виконайте лише перед першим запуском
.\deployment\init-local.ps1

docker compose --env-file deployment/local/compose.env config --quiet
docker compose --env-file deployment/local/compose.env up --build -d
docker compose --env-file deployment/local/compose.env ps
```

### Linux і macOS (POSIX-сумісна оболонка)

```sh
# Лише для першого запуску; не перезаписуйте наявні секрети.
sh deployment/init-local.sh
docker compose --env-file deployment/local/compose.env config --quiet
docker compose --env-file deployment/local/compose.env up --build -d
docker compose --env-file deployment/local/compose.env ps
```

### Доступ і зупинка на обох платформах

Додайте `deployment/local/ca.crt` до довірених кореневих сертифікатів на своєму комп’ютері. Коли вивід `ps` покаже, що `client-app` має стан `healthy`, відкрийте <https://localhost:8443>. Якщо ви змінили `SGS_HTTPS_PORT`, використовуйте налаштований порт. Лише шлюз доступний з хоста через loopback. Для зупинки використовуйте `docker compose --env-file deployment/local/compose.env down` без параметра `-v`.

### Режим розробки

Щоб запустити сервіси в середовищі `Development`, замість команд вище виконайте один із наведених нижче скриптів. Він автоматично створить `deployment/local`, якщо каталог відсутній, додасть відсутні файли `appsettings.Development.json` і запустить Compose з параметрами `up -d --build --wait`. Наявні налаштування збережуться.

| Дія | Windows (PowerShell) | Linux і macOS |
| --- | --- | --- |
| Запуск | `.\deployment\dev-backend.ps1` | `sh deployment/dev-backend.sh` |
| Стан | `.\deployment\dev-backend.ps1 ps` | `sh deployment/dev-backend.sh ps` |
| Зупинка | `.\deployment\dev-backend.ps1 down` | `sh deployment/dev-backend.sh down` |

### Локальні змінні середовища

Під час першого запуску `deployment/init-local.ps1` або `deployment/init-local.sh` створює `deployment/local/compose.env` і TLS-сертифікати. Редагуйте цей файл локально та передавайте його через `--env-file` у командах Compose. Файл виключено з Git. Для повторного запуску використовуйте наявний файл із паролем PostgreSQL, секретом JWT і ключами внутрішніх сервісів. Порт вебінтерфейсу задає `SGS_HTTPS_PORT` (типово `8443`).

Для запуску інтерфейсу без запитів до моделей залиште ключі провайдерів порожніми та `SGS_ATOMIC_EVALUATION_ENABLED=false` (типове значення).

Щоб увімкнути фонове оцінювання через OpenRouter, задайте у `compose.env` такі змінні:

| Змінна | Значення |
| --- | --- |
| `SGS_ATOMIC_EVALUATION_ENABLED` | `true` |
| `SGS_MODEL_PROVIDER` | `OpenRouter` |
| `SGS_OPENROUTER_MODEL` | Ідентифікатор моделі в OpenRouter |
| `SGS_OPENROUTER_API_KEY` | Ваш ключ OpenRouter |
| `SGS_ATOMIC_MODEL_PROVIDER` | Ідентифікатор провайдера, який обслуговує вибрану модель в OpenRouter |
| `SGS_OPENROUTER_MAX_TOKENS` | Максимальна кількість токенів відповіді, типово `8000` |
| `SGS_ATOMIC_REVIEW_BUDGET` | Ліміт додаткових перевірок, типово `3` |

Після редагування перевірте конфігурацію через `docker compose --env-file deployment/local/compose.env config --quiet` і застосуйте її через `docker compose --env-file deployment/local/compose.env up -d`. Запити до OpenRouter можуть бути платними.

[MIT © Осипчук Антон Олексійович](https://git.ztu.edu.ua/ipz/2021-2025/ipz-21-3/anton-osypchuk/student-grading-system/-/blob/0aaedaa2e4bc5825857a4c40e59de0013de5b946/LICENSE) — посилання на ліцензію початкового проєкту.
