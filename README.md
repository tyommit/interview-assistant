<div align="center">

**Русский** &nbsp; / &nbsp; [English](docs/README.en.md)

<img src="docs/assets/cover.svg" width="100%" alt="Interview Assistant · Zoom + Realtime">

# Interview Assistant

**Тренируйтесь отвечать на технические вопросы в Zoom на русском и английском.**

[![Windows CI](https://github.com/tyommit/interview-assistant/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/tyommit/interview-assistant/actions/workflows/windows.yml)
[![Linux + macOS builds](https://github.com/tyommit/interview-assistant/actions/workflows/desktop.yml/badge.svg?branch=main)](https://github.com/tyommit/interview-assistant/actions/workflows/desktop.yml)
[![Apple Silicon startup](https://github.com/tyommit/interview-assistant/actions/workflows/apple-silicon.yml/badge.svg?branch=main)](https://github.com/tyommit/interview-assistant/actions/workflows/apple-silicon.yml)
![Windows x64](https://img.shields.io/badge/Windows-1.4.0-3578bd)
![Linux + macOS](https://img.shields.io/badge/Linux_%C2%B7_macOS-1.5.0_preview-55d6b6)

[Windows](#быстрый-старт) · [Linux и macOS](docs/desktop.md) · [Смена языка](#смена-языка) · [Инструкция](outputs/InterviewAssistant/Инструкция.md) · [Проверки](docs/testing.md) · [Архитектура](docs/architecture.md)

</div>

Запустите настольный Zoom, попросите напарника задать вопрос и попробуйте ответить своими словами. Interview Assistant покажет краткую формулировку вопроса и начнёт выводить ответ по частям поверх окна встречи. В саму встречу приложение ничего не пишет.

> [!IMPORTANT]
> Используйте помощник только там, где разрешены ИИ-подсказки и участники согласны на передачу звука в OpenAI. API платный. Даже реплики, которые отсеет фильтр «Только технические», могут расходовать кредиты.

## Выберите систему

| Платформа | Сборка | Для запуска |
| --- | --- | --- |
| [Windows x64](#быстрый-старт) | 1.4.0 · EXE | .NET Framework 4.8. Ключ сохраняется в профиле Windows. |
| [Linux x64 и ARM64](docs/desktop.md#linux) | 1.5.0 preview · TAR.GZ | PipeWire, X11 или XWayland и совместимый настольный Zoom. |
| [macOS · Apple Silicon и Intel](docs/desktop.md#macos) | 1.5.0 preview · ZIP | macOS 15 или новее. Требуется разрешение на захват системного звука. |

[Инструкция для Linux и macOS](docs/desktop.md) охватывает установку, разрешения и сборку из исходников. В этих версиях оба языка в одном приложении, ключ вводится при каждом запуске, а клавиши F2 и F3 работают в активном окне помощника. Проверки в реальной встрече ещё не было.

## Как это выглядит

**Напарник** спрашивает, зачем в транзакции нужна точка сохранения. Затем уточняет «А изменения до неё останутся?» Помощник учитывает предыдущую тему, поэтому повторять весь вопрос не нужно.

<p align="center">
  <img src="docs/assets/savepoint-ru.png" width="800" alt="Окно версии 1.4.0 с примером отката к точке сохранения. Кнопка English находится вверху рядом с закреплением окна.">
  <br>
  <sub>Окно приложения с учебным примером. Звонок и микрофон выключены.</sub>
</p>

| Во время тренировки | Что делать |
| --- | --- |
| Нужен короткий ответ | Оставьте обычный режим. Модель получает ориентир в 3–4 фразы, до 70 слов. |
| Хочется разобрать пример | Выберите «Расширенный ответ» перед следующим вопросом. Ориентир в 5–7 фраз, до 130 слов. |
| Вопрос пропущен | Выберите «Удерживать F3», зажмите <kbd>F3</kbd>, повторите вопрос и отпустите клавишу. |
| Нужен перерыв | Нажмите <kbd>F2</kbd> и дождитесь статуса «Пауза». Повторное нажатие возобновит сеанс с недавним контекстом. |
| Встреча закончилась | Нажмите «Стоп» или <kbd>Esc</kbd> в окне помощника. Контекст очистится. |

## Смена языка

Нажмите **English** или **Русский** в верхней панели до запуска или после «Стоп». Язык меняется у интерфейса, новых заголовков, ответов и тестового вопроса. Текст уже полученного ответа остаётся прежним. Во время сеанса, паузы и теста кнопка недоступна.

На Linux и macOS можно выбрать язык при запуске с помощью `--ru` или `--en`. На Windows начальный язык определяется файлом.

| Язык при запуске | Файл | Команда сборки из папки приложения |
| --- | --- | --- |
| Русский | `InterviewAssistant.exe` | `.\build.ps1` |
| [English](docs/README.en.md) | `InterviewAssistant.en.exe` | `.\build.ps1 -Language en` |

На Windows достаточно одной сборки. Обе поддерживают два языка и используют общий ключ в вашем профиле Windows. При новом запуске возвращается начальный язык выбранного файла.

## Быстрый старт

Для этой инструкции понадобятся **Windows x64**, .NET Framework 4.8 с WPF и System.Speech, настольный Zoom Workplace и ключ проекта OpenAI с доступом к Realtime. Браузерный Zoom не поддерживается. Сборка использует системный компилятор C#.

### 1. Получите код и соберите программу

Откройте PowerShell в папке для проектов. Если Git не установлен, [скачайте исходники ZIP](https://github.com/tyommit/interview-assistant/archive/refs/heads/main.zip), распакуйте архив, откройте PowerShell в папке с README и выполните только последнюю команду.

```powershell
git clone https://github.com/tyommit/interview-assistant.git
Set-Location interview-assistant
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\outputs\InterviewAssistant\build.ps1
```

Параметр `RemoteSigned` действует только для этого запуска PowerShell. Если Windows блокирует скрипты из скачанного архива, используйте `git clone`. На рабочем устройстве соблюдайте политику вашей организации.

### 2. Настройте ключ один раз

```powershell
powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File .\outputs\Setup-Interview.ps1
```

Вставьте [ключ API](https://platform.openai.com/api-keys) в окно и нажмите «Проверить и сохранить». Проверка запрашивает список моделей и требует права Models Read. Ключ хранится в профиле Windows с шифрованием DPAPI. Если файл уже существует, мастер его не перезапишет. [Подробнее о данных и ключах](SECURITY.md).

### 3. Запустите помощник

```powershell
.\outputs\InterviewAssistant\InterviewAssistant.exe
```

При запуске захват выключен. Для проверки без встречи нажмите **«Тест GPT»**. Нужен голос Windows на выбранном языке. В API уйдёт один платный синтетический вопрос.

Для тренировки подключите звук в Zoom, нажмите **«Начать Zoom»** и дождитесь **«Слушаю Zoom»**. Оставьте «Мой голос → OpenAI» в положении «Выкл», если помощнику не нужен ваш микрофон. Переключатель микрофона в Zoom не управляет микрофоном помощника.

> [!TIP]
> Если подсказка не меняется, проверьте статус внизу окна. При пропуске реплики на экране остаётся прошлый ответ. [Разбор проблем со звуком и подключением](outputs/InterviewAssistant/Инструкция.md#проверка-и-восстановление-связи).

## Что проверено

Для 1.4.0 проверены обе сборки, переключение языка, работа окна и формирование запросов на имитаторе. Качество ответов и задержка в живом Zoom на двух языках пока не измерены. Ранее опубликованные замеры относятся к русской версии 1.3.5.

[Методика, ограничения и известные ошибки](docs/testing.md) · [Изменения версии](CHANGELOG.md)

## Для разработчиков

[Клиент Linux и macOS](desktop/App/) и [его тесты](desktop/Tests/) используют .NET 10. Запустите `dotnet run --project desktop/Tests/DesktopTests.csproj` из корня проекта.

Для автономной проверки Windows в PowerShell 7 не нужны ключ API, звуковое устройство или встреча Zoom.

```powershell
pwsh -NoProfile -File .\scripts\check-offline.ps1
```

[Исходники и тесты](outputs/InterviewAssistant/src/) · [Как устроен сеанс](docs/architecture.md) · [Как внести изменения](CONTRIBUTING.md) · [Сообщить об ошибке](https://github.com/tyommit/interview-assistant/issues/new/choose)

## Лицензия

Код опубликован для ознакомления. Открытая лицензия пока не выбрана.
