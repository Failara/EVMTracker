# Матеріали для демонстрації на захисті

Цей документ задає спільну послідовність для усного пояснення, показу функцій EVMTracker і переходу до відповідних частин коду. Діаграми використовують Mermaid; перед захистом їх можна відкрити у Markdown-переглядачі, який підтримує Mermaid, або перенести до слайдів.

Окремий покроковий сценарій доповіді, пояснення коду та відповіді на типові запитання винесені в [defense-guide.md](defense-guide.md). Цей файл зберігає діаграми й основні матеріали для демонстрації.

## 1. Use case: можливості системи

```mermaid
flowchart LR
    User[Користувач Telegram]
    Bot[Telegram Bot API]
    Rpc[EVM JSON-RPC]

    subgraph EVMTracker[Система EVMTracker]
        UCAdd([Додати адресу й мережу])
        UCList([Переглянути список адрес])
        UCRemove([Припинити відстеження в мережі])
        UCHelp([Отримати довідку])
        UCStatus([Перевірити доступність Watchlist])
        UCIndex([Індексувати підтверджені ERC-20 події])
        UCMatch([Зіставити переказ з активними підписками])
        UCDeliver([Надіслати Telegram-сповіщення])
        UCRetry([Повторити доставку після тимчасової помилки])
        UCReorg([Обробити реорганізацію блокчейну])
    end

    User --- UCAdd
    User --- UCList
    User --- UCRemove
    User --- UCHelp
    User --- UCStatus
    User --- UCDeliver
    Bot --- UCAdd
    Bot --- UCList
    Bot --- UCRemove
    Bot --- UCHelp
    Bot --- UCStatus
    Bot --- UCDeliver
    Rpc --- UCIndex
    Rpc --- UCReorg

    UCIndex -. "<<include>>" .-> UCMatch
    UCDeliver -. "<<extend>> збіг підписки" .-> UCMatch
    UCRetry -. "<<extend>> тимчасова помилка" .-> UCDeliver
    UCReorg -. "<<extend>> змінився хеш блока" .-> UCIndex
```

**Пояснення:** користувач через Telegram додає адресу в конкретній мережі, переглядає список, припиняє відстеження, запитує довідку або перевіряє доступність Watchlist. EVM JSON-RPC надає індексатору блоки й логи. Коли знайдено відповідний переказ, система шукає підписки й надсилає сповіщення через Telegram Bot API. Повтор доставки та обробка реорганізації показані як умовні розширення цих сценаріїв. Суцільні лінії позначають участь актора; пунктирні `include` та `extend` — зв’язки сценаріїв.

PNG-версія для слайдів: ![Use case діаграма EVMTracker](use-case.png).

## 2. Архітектура та потік події

```mermaid
flowchart LR
    User[Користувач] <--> Telegram[Telegram Bot API]
    Telegram <--> Gateway[Telegram Gateway\nlong polling, надсилання]
    Gateway -- HTTP команди й запити --> Watchlist[Watchlist API]
    Gateway --> GDB[(Telegram Gateway DB\nдоставки, спроби)]
    Watchlist --> WDB[(Watchlist DB\nадреси, мережі, outbox)]

    Watchlist -- outbox: події підписок --> MQ[RabbitMQ\nдовговічні черги]
    Indexer -- HTTP replay/bootstrap --> Watchlist
    MQ -- події підписок: проєкція --> Indexer[EVM Indexer\nфільтровані логи, checkpoint, reorg]
    Indexer <--> RPC[EVM JSON-RPC]
    Indexer --> IDB[(Indexer DB\ncheckpoint, блоки, перекази)]
    Indexer -- TransferObserved / TransferOrphaned --> MQ

    MQ -- події підписок і переказів --> Notification[Notification Worker\nзіставлення та форматування]
    Notification --> NDB[(Notification DB\nпроєкції, сповіщення, inbox/outbox)]
    Notification -- TelegramDeliveryRequested --> MQ
    MQ -- запит на доставку --> Gateway
```

Чотири сервіси мають окремі PostgreSQL-бази й працюють лише зі своїми даними. Telegram Gateway звертається до Watchlist API через HTTP, а індексатор використовує HTTP replay/bootstrap, щоб відновити свою проєкцію підписок. Подальші зміни підписок і події переказів передаються через RabbitMQ. Notification зіставляє переказ із підписками й публікує запит доставки; Gateway споживає його та викликає Telegram Bot API.

PNG-версія для слайдів: ![Архітектурна діаграма EVMTracker](Arch.png).

## 3. Структура баз даних

Діаграму розділено за чотирма базами даних, якими володіють окремі сервіси. В таблицях наведено ключі й основні для роботи поля; службові дати, поля повторних спроб та індекси можуть бути не показані. Позначено лише зовнішні ключі, реально налаштовані в EF Core. Ідентифікатори підписок і подій, що переходять між сервісами, не є міжбазовими FK.

### Watchlist DB

```mermaid
erDiagram
    TRACKED_ADDRESSES ||--o{ TRACKED_ADDRESS_NETWORKS : "FK TrackedAddressId"
    TRACKED_ADDRESSES {
        uuid Id PK
        string Address
        long TelegramUserId
        long TelegramChatId
        string Label
        bool IsActive
        datetime CreatedAtUtc
    }
    TRACKED_ADDRESS_NETWORKS {
        uuid TrackedAddressId PK, FK
        long ChainId PK
        long TelegramUserId
        string Address
    }
    OUTBOX_MESSAGES {
        uuid Id PK
        string EventType
        int EventVersion
        string Payload
        datetime ProcessedAtUtc
        int DeliveryAttempts
        datetime NextAttemptAtUtc
        datetime DeadLetteredAtUtc
    }
```

### EVM Indexer DB

```mermaid
erDiagram
    INDEXER_CHECKPOINTS {
        long ChainId PK
        long NextBlockNumber
        int CurrentRangeSize
        datetime UpdatedAtUtc
    }
    PROCESSED_TRANSFERS {
        uuid Id PK
        uuid ObservedEventId
        long ChainId
        string TransactionHash
        long LogIndex
        long BlockNumber
        string BlockHash
        string TokenContract
        string FromAddress
        string ToAddress
        string RawValue
        string TokenSymbol
        bool IsOrphaned
    }
    CANONICAL_BLOCKS {
        long ChainId PK
        long BlockNumber PK
        string BlockHash
        datetime RecordedAtUtc
    }
    INDEXER_WATCHLIST_PROJECTION {
        uuid TrackedAddressId PK
        long ChainId PK
        string Address
        datetime UpdatedAtUtc
    }
    WATCHLIST_INBOX_MESSAGES {
        uuid EventId PK
        string EventType
        datetime ProcessedAtUtc
    }
    OUTBOX_MESSAGES {
        uuid Id PK
        string EventType
        int EventVersion
        string Payload
        datetime ProcessedAtUtc
        int DeliveryAttempts
        datetime NextAttemptAtUtc
        datetime DeadLetteredAtUtc
    }
```

У `PROCESSED_TRANSFERS` є окремий унікальний індекс на `ObservedEventId` і складений унікальний індекс на `ChainId + TransactionHash + LogIndex`.

### Notification DB

```mermaid
erDiagram
    WATCHLIST_PROJECTION {
        uuid TrackedAddressId PK
        long ChainId PK
        long TelegramUserId
        long TelegramChatId
        string Address
        string Label
        datetime UpdatedAtUtc
    }
    TRANSFER_NOTIFICATIONS {
        uuid Id PK
        uuid SubscriptionId
        uuid SourceEventId
        uuid DeliveryEventId UK
        long ChainId
        string Direction
        string TokenContract
        string DisplayAmount
        string TransactionHash
        long BlockNumber
        bool IsOrphaned
        datetime OrphanedAtUtc
        uuid CorrectionDeliveryEventId
    }
    INBOX_MESSAGES {
        uuid EventId PK
        string EventType
        datetime ProcessedAtUtc
    }
    ORPHANED_TRANSFERS {
        uuid EventId PK
        long ChainId
        string TransactionHash
        long LogIndex
        string FormerBlockHash
        datetime OrphanedAtUtc
    }
    OUTBOX_MESSAGES {
        uuid Id PK
        string EventType
        int EventVersion
        string Payload
        datetime ProcessedAtUtc
        int DeliveryAttempts
        datetime NextAttemptAtUtc
        datetime DeadLetteredAtUtc
    }
```

У `TRANSFER_NOTIFICATIONS` унікальні `DeliveryEventId` і комбінація `SubscriptionId + ChainId + TransactionHash + LogIndex`. У `ORPHANED_TRANSFERS` унікальна комбінація `ChainId + TransactionHash + LogIndex + FormerBlockHash`.

### Telegram Gateway DB

```mermaid
erDiagram
    TELEGRAM_DELIVERIES ||--o{ TELEGRAM_DELIVERY_ATTEMPTS : "FK EventId"
    TELEGRAM_DELIVERIES {
        uuid EventId PK
        uuid NotificationId UK
        long TelegramChatId
        string Message
        string ParseMode
        string Status
        int AttemptCount
        int TelegramMessageId
        datetime RequestedAtUtc
        datetime DeliveredAtUtc
    }
    TELEGRAM_DELIVERY_ATTEMPTS {
        uuid EventId PK, FK
        int AttemptNumber PK
        datetime AttemptedAtUtc
        datetime CompletedAtUtc
        string Outcome
        int TelegramMessageId
        long RetryDelayMilliseconds
    }
```

**Як пояснити схему:** Watchlist зберігає підписки та їхній outbox. Indexer має checkpoint, власну копію підписок, inbox, перекази, хеші канонічних блоків і outbox. Notification окремо зберігає копію підписок, inbox, сформовані сповіщення, відомості про orphaned-перекази й outbox. Telegram Gateway зберігає запити на доставку та їхні спроби. У межах цієї схеми є лише два набори FK: адреса → мережі та доставка → спроби; зв’язки між базами сервісів проходять через події й ідентифікатори, без міжбазових FK.

PNG-версія для слайдів: ![ER-діаграма чотирьох баз даних EVMTracker](DB.png).

## 4. Послідовність демонстрації: функція → робота → код

Орієнтир — 5–7 хвилин. На кожному кроці спочатку назвати функцію з use case, потім показати її в продукті, а тоді за потреби відкрити один відповідний файл коду.

| Крок | Функція з use case | Що показати в продукті | Код для пояснення |
|---|---|---|---|
| 1 | Перевірити стан системи | `docker compose ps --all`; готовність API `http://localhost:5150/health/ready` | `src/Services/Watchlist/EVMTracker.Watchlist.Api/Program.cs` |
| 2 | Додати адресу і мережу | У Telegram: `/start`, потім `/add <мережа> <0x-адреса> <назва>` | `src/Services/TelegramGateway/EVMTracker.TelegramGateway.Application/Commands/TelegramCommandService.cs`; `src/Services/Watchlist/EVMTracker.Watchlist.Application/TrackedAddresses/AddTrackedAddressCommandHandler.cs` |
| 3 | Переглянути підписки | У Telegram: `/list`; за потреби показати відповідь API | `src/Services/Watchlist/EVMTracker.Watchlist.Api/Endpoints/WatchlistEndpoints.cs` |
| 4 | Виявити підтверджений ERC-20 переказ | Показати логи індексатора або підготовлений переказ у тестовій мережі; пояснити підтвердження та фільтр за адресами | `src/Services/EvmIndexer/EVMTracker.EvmIndexer.Application/Indexing/EvmIndexerProcessor.cs`; `src/Services/EvmIndexer/EVMTracker.EvmIndexer.Application/Decoding/Erc20TransferLogDecoder.cs` |
| 5 | Зіставити подію й отримати сповіщення | Показати повідомлення бота з мережею, токеном, сумою та транзакцією | `src/Services/Notification/EVMTracker.Notification.Application/Transfers/TransferEventProcessor.cs`; `src/Services/Notification/EVMTracker.Notification.Application/Transfers/TransferNotificationRenderer.cs` |
| 6 | Пояснити надійну доставку | Показати запис/статус у логах Gateway або RabbitMQ; пояснити повторну спробу й захист від дублювання | `src/Services/TelegramGateway/EVMTracker.TelegramGateway.Application/Delivery/TelegramDeliveryProcessor.cs`; `src/Services/TelegramGateway/EVMTracker.TelegramGateway.Infrastructure/Persistence/TelegramDeliveryStore.cs` |
| 7 | Видалити підписку (необов’язкове завершення) | Після показу сповіщення виконати `/remove <мережа> <0x-адреса>` і ще раз `/list` | `src/Services/TelegramGateway/EVMTracker.TelegramGateway.Application/Commands/TelegramCommandService.cs`; `src/Services/Watchlist/EVMTracker.Watchlist.Application/TrackedAddresses/RemoveTrackedAddressCommandHandler.cs` |

### Текст-переходи між кроками

1. «Спершу перевірю готовність сервісів, які приймають команду, індексують блокчейн і доставляють повідомлення».
2. «Перша користувацька функція — створити підписку на адресу в конкретній мережі. Додаю її через бота».
3. «Перевірю, що підписка збережена і користувач може побачити свій список».
4. «Тепер система шукає тільки підтверджені Transfer-події, у яких адреса є відправником або отримувачем».
5. «Після знаходження події Notification визначає напрямок переказу для підписки та готує повідомлення».
6. «Gateway фіксує запит і результат доставки, тому повторна спроба не повинна створити друге логічне сповіщення».

## 5. Маршрут захисту на 8–10 хвилин

Слайди та діаграми можна винести в окрему презентацію. Показ продукту й коду провести за таблицею з попереднього розділу, не перемикаючись між вкладками без пояснення.

| Час | Частина | Що сказати / показати |
|---|---|---|
| 0:00–1:00 | Тема й проблема | Моніторинг адрес потребує фільтрації потоку блокчейну, надійної обробки подій і доставки повідомлень. Назвати тему роботи. |
| 1:00–2:00 | Мета й результат | Мета — розробити та оцінити модель організації такого моніторингу в мікросервісній системі. Практичний результат — EVMTracker, Telegram-бот і сервіси для індексації, зіставлення та доставки ERC‑20 сповіщень. |
| 2:00–3:30 | Архітектура й дані | Показати архітектурну схему. Пояснити чотири сервіси, RabbitMQ та окремі PostgreSQL-бази; підкреслити, що сервіси не читають БД один одного. |
| 3:30–7:00 | Живе демо | Послідовно показати готовність, `/add`, `/list`, тестовий переказ, сповіщення; за наявності часу — `/remove`. Для кожної дії назвати відповідний use case. |
| 7:00–8:30 | Короткий показ коду | Відкрити лише обробник додавання підписки, процесор індексації та процесор зіставлення/доставки. Пояснювати шлях конкретної події, а не переглядати файли поспіль. |
| 8:30–9:00 | Висновок | Підсумувати практичну цінність і компроміс: незалежність сервісів і відновлення проти складності розподіленої системи. Передати слово для запитань. |

Якщо регламент коротший, скоротити пояснення технологій і розділ коду, але залишити наскрізний сценарій `додати адресу → знайти переказ → отримати повідомлення`.

### Коротке формулювання мети, об’єкта й предмета

- **Мета:** розробити й оцінити мікросервісну модель моніторингу вибраних EVM-адрес за ERC‑20 переказами з доставкою сповіщень.
- **Об’єкт:** процеси моніторингу подій і переказів у мережах EVM.
- **Предмет:** архітектурні та програмні засоби організації цього моніторингу в мікросервісній системі.
- **Практичний результат:** працюючий прототип із керуванням підписками через Telegram, фільтрованою індексацією, зіставленням і доставкою повідомлень.

## 6. Який код пояснювати

Відкрити файли у такій послідовності й показати лише ключовий метод/фрагмент:

1. **Додавання підписки — `AddTrackedAddressCommandHandler.cs`.** Пояснити валідацію EVM-адреси й мереж, перевірку правил підписки, запис через repository та створення інтеграційної події в outbox під час того самого збереження.
2. **Індексація — `EvmIndexerProcessor.cs`.** Пояснити відновлення збереженої контрольної точки, обчислення safe head з урахуванням підтверджень, отримання Transfer-логів для адрес зі списку, декодування, перевірку canonical hash і спільне збереження результату та checkpoint.
3. **Зіставлення — `TransferEventProcessor.cs`.** Показати пошук збігів за відправником і отримувачем, визначення напрямку переказу й підготовку стабільного запиту на доставку.
4. **Доставка — `TelegramDeliveryProcessor.cs`.** Пояснити журнал спроб, rate limiter, повтори для тимчасових помилок і завершальний статус.

Головна фраза для переходу: «Покажу, як одна подія проходить систему: команда створює підписку, індексатор знаходить лог, сервіс сповіщень зіставляє його, а Gateway надсилає повідомлення».

Не потрібно читати реалізацію кожного класу чи всі налаштування. Якщо попросять заглибитися, тоді відкрити domain policy, збереження outbox/inbox або відповідні тести.

## 7. Ймовірні запитання комісії

| Запитання | Коротка відповідь |
|---|---|
| Чому мікросервіси, а не моноліт? | Тут важливі окремі навантаження та залежності: RPC-індексація, керування підписками й Telegram-доставка мають власні дані та можуть відновлюватися окремо. Це додає інфраструктурної складності; для невеликого навантаження модульний моноліт теж може бути кращим вибором. |
| Чому RabbitMQ? | Він розв’язує сервіси в часі: виробник події та її споживач не мають працювати в одному HTTP-запиті. Черги також підтримують повторну доставку й буферизацію під час коротких збоїв. |
| Як відбираються ERC‑20 перекази? | `Transfer` — стандартна подія контракту ERC‑20. Індексатор запитує логи з фільтрами за topics відправника та отримувача для адрес зі списку, потім декодує адресу, суму та індекс логу. |
| Для чого підтвердження блоків? | Щоб не сповіщати одразу про подію з найновішого блока, який ще може бути замінений у разі реорганізації. Це компроміс між затримкою й ризиком нестабільності. |
| Що стається після перезапуску? | Індексатор продовжує з checkpoint. Події передаються через outbox, а споживачі зберігають inbox/ідентичності для ідемпотентної обробки. |
| Чи гарантується доставка рівно один раз? | Усередині системи забезпечується одна логічна дія для стабільного ID та повторної обробки. Для зовнішнього Telegram API абсолютне «рівно один раз» гарантувати не можна: після мережевого таймауту результат запиту може бути невідомий. Система зберігає спроби та повторює тимчасові помилки. |
| Що відбувається при реорганізації? | Індексатор зберігає обмежене вікно хешів canonical-блоків. При розбіжності він шукає спільного предка, відкочує checkpoint і публікує події про orphaned-перекази; сервіс сповіщень позначає їх і за потреби надсилає корекцію. |
| Як доведено ефективність фільтрації? | У локальному smoke baseline для тестового набору broad-запит повернув 51 лог, а фільтр за адресою — 1. Це один запуск і локальний набір, тож він показує напрямок ефекту, але не є статистично узагальненим вимірюванням. Для сильнішого висновку потрібні повтори й статистичний підсумок. |
| Які обмеження має система? | Вона залежить від доступності та лімітів RPC, Telegram і брокера; Compose-розгортання розраховане на один хост. Реалізований сценарій зосереджений на ERC‑20 Transfer і Telegram, а не на всіх типах блокчейн-подій чи високодоступному кластері. |
| Як захищені секрети й дані? | Токени та RPC налаштовуються поза кодом через секрети/змінні середовища; журнали редагують чутливі значення. Кожен сервіс має власну БД і не читає бази інших сервісів. |

На запитання про наукову новизну варто відділяти **інженерний результат** від **експериментального висновку**: реалізовано та задокументовано відтворювану модель із перевірками відновлення; кількісні твердження слід обмежувати реально зібраними повторними вимірюваннями.

## 8. Підготовка демо

- Запустити `docker compose up --build --detach` і переконатися, що контейнери здорові.
- Перевірити бота, активну EVM-мережу та RPC; підготувати адресу і transaction hash для демонстрації, якщо live-переказ довго підтверджується.
- Встановити `EVM_START_BLOCK` поблизу тестового діапазону до першого запуску індексатора; перевірити адресу та підтримувану назву мережі.
- Переконатися, що адреса додана саме для мережі, в якій буде тестовий переказ.
- Через підтвердження блоків повідомлення не з’являється миттєво. Заздалегідь перевірити доступність RPC і знати, який екран/журнал показати під час очікування.
- Не показувати `.env`, токен Telegram, RPC-ключ або інші секрети на записі чи слайдах.

Детальна конфігурація описана в [`docker-deployment.md`](../operations/docker-deployment.md), схема сервісів — у [`c4-model.md`](../architecture/c4-model.md), а перелік Telegram-команд — у [`README.md`](../../README.md).
