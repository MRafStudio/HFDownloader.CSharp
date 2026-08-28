# HFDownloader: Инвентаризация покрытия Go → C#

## Сводка
- **Go проект**: 88 файлов (48 non-test)
- **C# проект**: 14 файлов
- **Покрытие**: ~35%

---

## 1. cmd/hfdownloader/main.go
**Назначение**: Точка входа, инициализация CLI, запуск сервера
**C# статус**: ✅ Реализован в `Program.cs` + `Cli.cs`
**Команды**:
- `hfdownloader` — root
- `hfdownloader download` — скачивание
- `hfdownloader list` — список
- `hfdownloader info` — информация
- `hfdownloader analyze` — анализ
- `hfdownloader config` — настройки
- `hfdownloader serve` — сервер
- `hfdownloader version` — версия
- `hfdownloader proxy` — прокси (❌)
- `hfdownloader mirror` — зеркала (❌)
- `hfdownloader rebuild` — перестроение кэша (❌)

---

## 2. internal/cli/ (19 файлов)
| Файл Go | Назначение | C# аналог | Статус |
|---------|-----------|-----------|--------|
| `analyze.go` | CLI команда analyze | `Cli.cs` (часть) | ⚠️ Частично |
| `config.go` | CLI команда config | `Cli.cs` (часть) | ⚠️ Частично |
| `download_test.go` | Тесты download | Отсутствует | ❌ Нет тестов |
| `info.go` | CLI команда info | `Cli.cs` (часть) | ⚠️ Частично |
| `list.go` | CLI команда list | `Cli.cs` (часть) | ⚠️ Частично |
| `localdir_test.go` | Тесты localdir | Отсутствует | ❌ Нет тестов |
| `mirror.go` | CLI команда mirror | ❌ | ❌ Нет |
| `proxy.go` | CLI команда proxy | ❌ | ❌ Нет |
| `rebuild.go` | CLI команда rebuild | ❌ | ❌ Нет |
| `root.go` | Корневая команда CLI | `Cli.cs` | ✅ Есть |
| `serve.go` | CLI команда serve | `Cli.cs` | ✅ Есть |
| `version.go` | CLI команда version | `Cli.cs` | ✅ Есть |
| `*_test.go` | Тесты CLI | ❌ | ❌ Нет |

---

## 3. internal/server/ (14 файлов)
| Файл Go | Назначение | C# аналог | Статус |
|---------|-----------|-----------|--------|
| `api.go` | REST API handlers | `Server.cs` | ✅ Есть |
| `api_test.go` | Тесты API | ❌ | ❌ Нет |
| `coalesce.go` | Объединение кэша | ❌ | ❌ Нет |
| `coalesce_test.go` | Тесты coalesce | ❌ | ❌ Нет |
| `config.go` | Конфиг сервера | `ServerConfig.cs` | ✅ Есть |
| `dismiss_test.go` | Тесты dismiss | ❌ | ❌ Нет |
| `hardening_test.go` | Тесты hardening | ❌ | ❌ Нет |
| `integration_test.go` | Интеграционные тесты | ❌ | ❌ Нет |
| `jobs.go` | Управление заданиями | `JobManager.cs` | ✅ Есть |
| `jobs_test.go` | Тесты jobs | ❌ | ❌ Нет |
| `mirror.go` | API зеркал | ❌ | ❌ Нет |
| `server.go` | HTTP/TCP сервер | `Server.cs` | ✅ Есть |
| `websocket.go` | WebSocket | `WSHub.cs` | ✅ Есть |
| `websocket_test.go` | Тесты WS | ❌ | ❌ Нет |

**REST API endpoint'ы**:
| Endpoint | Go | C# | Статус |
|----------|-----|-----|--------|
| `GET /api/health` | ✅ | ✅ | ✅ |
| `POST /api/download` | ✅ | ✅ | ✅ |
| `GET /api/jobs` | ✅ | ✅ | ✅ |
| `GET /api/jobs/{id}` | ✅ | ✅ | ✅ |
| `DELETE /api/jobs/{id}` | ✅ | ✅ | ✅ |
| `POST /api/jobs/{id}/pause` | ✅ | ✅ | ✅ |
| `POST /api/jobs/{id}/resume` | ✅ | ✅ | ✅ |
| `POST /api/jobs/{id}/dismiss` | ✅ | ✅ | ✅ |
| `GET /api/settings` | ✅ | ✅ | ✅ |
| `POST /api/settings` | ✅ | ✅ | ✅ |
| `POST /api/plan` | ✅ | ✅ | ✅ |
| `GET /api/analyze/{repo}` | ✅ | ✅ | ✅ |
| `GET /api/cache` | ✅ | ❌ | ❌ Нет |
| `GET /api/cache/{repo}` | ✅ | ❌ | ❌ Нет |
| `POST /api/cache/rebuild` | ✅ | ❌ | ❌ Нет |
| `DELETE /api/cache/{repo}` | ✅ | ❌ | ❌ Нет |
| `GET /api/mirror/targets` | ✅ | ❌ | ❌ Нет |
| `POST /api/mirror/targets` | ✅ | ❌ | ❌ Нет |
| `DELETE /api/mirror/targets/{name}` | ✅ | ❌ | ❌ Нет |
| `POST /api/mirror/diff` | ✅ | ❌ | ❌ Нет |
| `POST /api/mirror/push` | ✅ | ❌ | ❌ Нет |
| `POST /api/mirror/pull` | ✅ | ❌ | ❌ Нет |
| `GET /api/ws` | ✅ | ✅ | ✅ |

---

## 4. internal/tui/ (4 файла)
| Файл Go | Назначение | C# аналог | Статус |
|---------|-----------|-----------|--------|
| `branchpicker.go` | Выбор ветки (TUI) | ❌ | ❌ Нет |
| `progress.go` | Прогресс (TUI) | ❌ | ❌ Нет |
| `selector.go` | Селектор (TUI) | ❌ | ❌ Нет |
| `styles.go` | Стили (TUI) | ❌ | ❌ Нет |

**Вывод**: TUI (текстовый UI) полностью отсутствует. Это интерактивный интерфейс с ncurses-подобным поведением.

---

## 5. pkg/hfdownloader/ (30 файлов)
| Файл Go | Назначение | C# аналог | Статус |
|---------|-----------|-----------|--------|
| `client.go` | HTTP клиент | `HuggingFaceApi.cs` | ✅ Есть |
| `doc.go` | Документация | ❌ | ℹ️ Не нужно |
| `download_test.go` | Тесты скачивания | ❌ | ❌ Нет тестов |
| `downloader.go` | Движок скачивания | `Downloader.cs` | ✅ Есть |
| `errors.go` | Типы ошибок | `Models.cs` | ✅ Есть |
| `example_test.go` | Примеры | ❌ | ❌ Нет |
| `filtermatch_test.go` | Тесты фильтрации | ❌ | ❌ Нет тестов |
| `flaky_test.go` | Тесты flaky | ❌ | ❌ Нет тестов |
| `fscopy.go` | Копирование файлов | ❌ | ❌ Нет |
| `fscopy_test.go` | Тесты копирования | ❌ | ❌ Нет |
| `hfcache.go` | Управление кэшем | `HFCache.cs` | ✅ Есть |
| `hfcache_test.go` | Тесты кэша | ❌ | ❌ Нет |
| `integration_test.go` | Интеграционные тесты | ❌ | ❌ Нет |
| `manifest.go` | Манифест кэша | `Manifest.cs` | ✅ Есть |
| `mirror.go` | Зеркала (mirrors) | ❌ | ❌ Нет |
| `mirror_test.go` | Тесты зеркал | ❌ | ❌ Нет |
| `pathsafe_test.go` | Тесты путей | ❌ | ❌ Нет |
| `plan.go` | Планирование скачивания | `PlanBuilder.cs` | ✅ Есть |
| `proxy.go` | Прокси | ❌ | ❌ Нет |
| `rebuild_script.go` | Скрипт перестроения кэша | ❌ | ❌ Нет |
| `resume_test.go` | Тесты resume | ❌ | ❌ Нет |
| `sync.go` | Синхронизация | ❌ | ❌ Нет |
| `targets.go` | Цели зеркал | ❌ | ❌ Нет |
| `typed_errors_test.go` | Тесты ошибок | ❌ | ❌ Нет |
| `types.go` | Основные типы | `Models.cs` | ✅ Есть |
| `types_test.go` | Тесты типов | ❌ | ❌ Нет |
| `utils.go` | Утилиты | Разбросано | ✅ Частично |
| `utils_test.go` | Тесты утилит | ❌ | ❌ Нет |
| `verify.go` | Верификация файлов | ❌ | ❌ Нет |
| `verify_test.go` | Тесты верификации | ❌ | ❌ Нет |

---

## 6. pkg/smartdl/ (19 файлов)
| Файл Go | Назначение | C# аналог | Статус |
|---------|-----------|-----------|--------|
| `analyzer.go` | Общий анализатор | `SmartDL.cs` (часть) | ⚠️ Частично |
| `analyzer_test.go` | Тесты анализатора | ❌ | ❌ Нет |
| `dataset.go` | Анализатор datasets | ❌ | ❌ Нет |
| `dataset_test.go` | Тесты datasets | ❌ | ❌ Нет |
| `diffusers.go` | Анализатор diffusers | ❌ | ❌ Нет |
| `diffusers_test.go` | Тесты diffusers | ❌ | ❌ Нет |
| `gguf.go` | Анализатор GGUF | ❌ | ❌ Нет |
| `gguf_mmproj_test.go` | Тесты GGUF mmproj | ❌ | ❌ Нет |
| `gguf_test.go` | Тесты GGUF | ❌ | ❌ Нет |
| `gguf_unsloth_test.go` | Тесты GGUF unsloth | ❌ | ❌ Нет |
| `lora.go` | Анализатор LoRA | ❌ | ❌ Нет |
| `lora_test.go` | Тесты LoRA | ❌ | ❌ Нет |
| `quantized.go` | Анализатор quantized | ❌ | ❌ Нет |
| `quantized_test.go` | Тесты quantized | ❌ | ❌ Нет |
| `specialized.go` | Специализированные типы | ❌ | ❌ Нет |
| `transformers.go` | Анализатор transformers | ❌ | ❌ Нет |
| `transformers_test.go` | Тесты transformers | ❌ | ❌ Нет |
| `types.go` | Типы SmartDL | ❌ | ❌ Нет |
| `types_test.go` | Тесты типов | ❌ | ❌ Нет |

**Вывод**: SmartDL — это система анализа форматов файлов для умного скачивания. Полностью отсутствует в C#.

---

## СВОДНАЯ ТАБЛИЦА ПОКРЫТИЯ

### По модулям:
| Модуль | Файлов в Go | Реализовано в C# | % покрытия |
|--------|------------|-----------------|-----------|
| `cmd/` | 1 | 1 | 100% |
| `internal/cli/` | 19 | ~6 | 35% |
| `internal/server/` | 14 | 7 | 50% |
| `internal/tui/` | 4 | 0 | 0% |
| `pkg/hfdownloader/` | 30 | ~8 | 30% |
| `pkg/smartdl/` | 19 | ~1 | 5% |
| **ИТОГО** | **88** | **~25** | **~30%** |

### По функциональности:
| Функция | Статус | Приоритет |
|---------|--------|-----------|
| CLI download | ✅ Работает | — |
| CLI list/info/analyze/config/serve/version | ✅ Работает | — |
| CLI proxy/mirror/rebuild | ❌ Не реализовано | 🔴 Высокий |
| Server REST API (15 endpoint'ов) | ✅ Работает | — |
| Server cache API (4 endpoint'а) | ❌ Не реализовано | 🟡 Средний |
| Server mirror API (6 endpoint'ов) | ❌ Не реализовано | 🟡 Средний |
| Server WebSocket | ✅ Работает | — |
| Download engine | ✅ Работает | — |
| HuggingFace API client | ✅ Работает | — |
| Plan builder | ✅ Работает | — |
| HFCache | ✅ Работает | — |
| File copy | ❌ Не реализовано | 🟡 Средний |
| File verification | ❌ Не реализовано | 🟡 Средний |
| SmartDL (анализаторы форматов) | ❌ Не реализовано | 🔴 Высокий |
| TUI (текстовый UI) | ❌ Не реализовано | 🟢 Низкий |
| Tests | ❌ Не реализовано | 🟢 Низкий |

---

## ПЛАН РЕАЛИЗАЦИИ (приоритезированный)

### 🔴 Высокий приоритет (критично для функциональности):
1. **Server cache API** — 4 endpoint'а (GET/DELETE cache, POST rebuild)
2. **Server mirror API** — 6 endpoint'ов (targets, diff, push, pull)
3. **pkg/hfdownloader** — mirror.go, proxy.go, targets.go, sync.go, rebuild_script.go
4. **SmartDL** — gguf.go, transformers.go, diffusers.go, lora.go, quantized.go, dataset.go, specialized.go

### 🟡 Средний приоритет (улучшение качества):
5. **pkg/hfdownloader** — verify.go (верификация файлов), fscopy.go (копирование)
6. **internal/server** — coalesce.go (объединение кэша)
7. **Тесты** — базовые unit тесты для core функциональности

### 🟢 Низкий приоритет (nice to have):
8. **TUI** — текстовый UI (branchpicker, progress, selector, styles)
9. **Тесты** — полный набор тестов

---

## КРИТИЧЕСКИЕ ЗАВИСИМОСТИ

Для реализации Server cache/mirror API нужны:
- `pkg/hfdownloader/mirror.go` — логика зеркал
- `pkg/hfdownloader/targets.go` — управление целями
- `pkg/hfdownloader/hfcache.go` — уже реализован в C#
- `pkg/hfdownloader/sync.go` — синхронизация
- `pkg/hfdownloader/rebuild_script.go` — скрипт перестроения

Для реализации SmartDL нужны:
- `pkg/smartdl/types.go` — базовые типы
- `pkg/smartdl/gguf.go` — анализ GGUF файлов
- `pkg/smartdl/transformers.go` — анализ transformers моделей
- `pkg/smartdl/diffusers.go` — анализ diffusers моделей
- `pkg/smartdl/lora.go` — анализ LoRA моделей
- `pkg/smartdl/quantized.go` — анализ quantized моделей
- `pkg/smartdl/dataset.go` — анализ датасетов
- `pkg/smartdl/specialized.go` — специализированные форматы

*/
