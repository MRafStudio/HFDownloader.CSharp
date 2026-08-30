# HFDownloader.CSharp

> C# port of [HuggingFace Model Downloader](https://github.com/bodaay/HuggingFaceModelDownloader) by [bodaay](https://github.com/bodaay)

**The fastest, smartest way to download models from HuggingFace Hub — in C#!**

[![.NET](https://img.shields.io/badge/.NET-9.0-512BD4?style=flat&logo=dotnet)](https://dotnet.microsoft.com)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
[![GitHub](https://img.shields.io/github/stars/MRafStudio/HFDownloader.CSharp?style=social)](https://github.com/MRafStudio/HFDownloader.CSharp)
[![GitHub](https://img.shields.io/github/forks/MRafStudio/HFDownloader.CSharp?style=social)](https://github.com/MRafStudio/HFDownloader.CSharp)

---

## 📋 О Проекте

Полноценный порт монолитного Go-проекта [HuggingFaceModelDownloader](https://github.com/bodaay/HuggingFaceModelDownloader) на C# .NET 9. Все 21 API endpoint, скачивание, верификация, кэш, зеркалирование — полностью реализованы.

### Что включено:

- **CLI** — `download`, `list`, `info`, `plan`, `analyze`, `serve`, `version`
- **HTTP Server** — REST API + WebSocket (16 endpoint: health, download, jobs, settings, plan, analyze, cache, mirror, ws)
- **Cache API** — управление кэшем моделей (4 endpoint)
- **Mirror API** — зеркалирование между репозиториями (6 endpoint)
- **Download Engine** — параллельное скачивание, верификация SHA256, retry
- **SmartDL** — мультипарт загрузка с чанками
- **GGUF Analyzer** — анализ GGUF моделей (архитектура, параметры, квантование, RAM-оценка)
- **Logger** — система логирования (Test/Null/Console)
- **Tests** — 56 unit-тестов (xUnit)

## 🚀 Быстрый Старт

### Установка .NET 9 SDK

```bash
# Windows (Chocolatey)
choco install dotnet-sdk

# Или скачай с https://dotnet.microsoft.com/download/dotnet/9.0
```

### Сборка

```bash
git clone https://github.com/MRafStudio/HFDownloader.CSharp.git
cd HFDownloader.CSharp
dotnet restore
dotnet build --configuration Release
```

### Использование

```bash
# Скачивание модели
dotnet run -- download --repo TheBloke/Mistral-7B-Instruct-v0.2-GGUF

# Список скачанных
dotnet run -- list

# Предпросмотр плана
dotnet run -- plan --repo TheBloke/Mistral-7B-Instruct-v0.2-GGUF

# Запуск сервера (REST API + WebSocket)
dotnet run -- serve --port 10081
```

### REST API

```bash
# Health check
curl http://127.0.0.1:10081/api/health

# Скачивание модели
curl -X POST http://127.0.0.1:10081/api/download \
  -H "Content-Type: application/json" \
  -d '{"repo": "TheBloke/Mistral-7B-Instruct-v0.2-GGUF"}'

# Список кэша
curl http://127.0.0.1:10081/api/cache
```

> **Примечание:** порт 10081 выбран потому что 10080 входит в список "небезопасных портов" Chrome/Edge (`ERR_UNSAFE_PORT`) и браузер откажется открывать его.

## 📊 Сравнение с оригиналом

| Компонент | Go (оригинал) | C# (порт) | Статус |
|-----------|---------------|-----------|--------|
| CLI commands | 7 | 7 | ✅ 100% |
| Core API | 11 | 11 | ✅ 100% |
| Cache API | 4 | 4 | ✅ 100% |
| Mirror API | 6 | 6 | ✅ 100% |
| Download engine | ✅ | ✅ | ✅ 100% |
| GGUF Analyzer | ✅ | ✅ | ✅ 100% |
| WebSocket | ✅ | ✅ | ✅ 100% |
| Unit tests | ❌ | 56 | ✅ |

## 📁 Структура проекта

```
HFDownloader.CSharp/
├── Program.cs              # Entry point
├── Cli.cs                  # CLI commands
├── Server.cs               # HTTP server + API routing
├── ServerCache.cs          # Cache API (4 endpoints)
├── ServerMirror.cs         # Mirror API (6 endpoints)
├── Downloader.cs           # Download engine
├── SmartDL.cs              # Chunked download
├── HuggingFaceApi.cs       # HF API client
├── PlanBuilder.cs          # Download plan builder
├── HFCache.cs              # Cache directory management
├── ManifestBuilder.cs      # Manifest writing
├── FileVerifier.cs         # SHA256 verification
├── FsCopyStream.cs         # Streaming file copy
├── Utils.cs                # Utility functions
├── Models.cs               # Core types (Job, PlanItem, etc.)
├── ServerConfig.cs         # Server configuration
├── WSHub.cs                # WebSocket hub
├── ILogger.cs              # Logging system
└── tests/                  # Unit tests (56 tests)
```

## 📄 Лицензия

Этот проект основан на [HuggingFaceModelDownloader](https://github.com/bodaay/HuggingFaceModelDownloader) под лицензией **Apache License 2.0**.

Весь новый код распространяется под лицензией **MIT**.

См. файл [LICENSE](LICENSE) для подробностей.

## 🔗 Ссылки

- [Оригинальный Go проект](https://github.com/bodaay/HuggingFaceModelDownloader)
- [HuggingFace Hub](https://huggingface.co)
- [.NET 9 Documentation](https://learn.microsoft.com/dotnet/csharp/)

## 🤝 Вклад

PRs приветствуются! Если нашёл баг или хочешь добавить фичу — открывай issue или pull request!

---

> Made with ❤️ by [MRafStudio](https://github.com/MRafStudio) — Based on ❤️ by [bodaay](https://github.com/bodaay)
