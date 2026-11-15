# NaviMod: данные Навигатора → HUD (знания и инструкция)
Модифицированный Яндекс.Навигатор отдаёт **структурированные** данные
(манёвр, полосы, камера, ETA, светофор, ограничение скорости) в YandexHUD
через broadcast — и в фоне, и при активном приложении. Документ фиксирует, что
выяснено на практике (Навигатор 31.1.5, SM-G973F), чтобы не повторять
исследование. Инструменты — `tools/NaviMod/`.

## 1. Почему понадобился мод

| Канал | Фон | Активное приложение |
| --- | --- | --- |
| Уведомление (`lane1..lane8`) | работает | **не обновляется** |
| Accessibility (дерево) | — | панель полос недостижима (нет view id) |
| Снимок экрана (type=3/G13) | — | работает, но нестабильно (полосы, TTL, кадры) |
| **Broadcast из мода** | работает | **работает** |

Проверено на устройстве: при развёрнутом Навигаторе фоновая панель
(`BackgroundGuidancePanelDataHandler.onUpdated`) не вызывается — её кормит
уведомление/Android Auto. Поэтому foreground-полосы берутся из UI-слоя.

## 2. Откуда в Навигаторе берутся данные

- **Фоновая панель** (`com.yandex.navikit.ui.guidance.background_guidance_panel.*`):
  `BackgroundGuidancePanelData` = `{event{maneuver{Action,distance,description},
  lanes{LanesData{LaneItem{highlighted LaneWithSize{lane LaneDirection},
  secondaryLanes[], laneKindImage ResourceId}}}, camera{distance}},
  eta{EtaInfo{distanceLeft,timeLeft,arrivalTime}, progress}, trafficLight}`.
  `LaneDirection` — enum с направлениями (STRAIGHT_AHEAD, LEFT45…RIGHT180,
  LEFT_SHIFT, RIGHT_FROM_LEFT…), 1:1 с битами G12.
- **UI-слой** (foreground): `LaneItem` в балуне и статус-панели, но **без
  `LaneDirection`** — только drawable-id (`context_lane_right90_large`,
  `context_lane_straightahead_large`, `context_lane_tram_icon_large`,
  `mapkit_styling_automotive_context_lane_*`). Направление и класс
  восстанавливаются по фрагментам имени ресурса.
- **Уведомление**: `BaseGuidanceNotificationViewBuilder.setLanes(RemoteViews,
  List<LaneItem>)` кладёт картинки в `lane1..lane8`.
- **Android Auto / CarApp**: `NavigationCarAppService` отдаёт только surface;
  structured lanes не отдаются, плюс нужен обход host-allowlist (см.
  ynavi-zee MINIMAP P1) — путь не выбран.

## 3. Что патчит `patch_nav.py`

| ID | Якорь | Назначение |
| --- | --- | --- |
| H1 | любая реализация `BackgroundGuidancePanelDataHandler.onUpdated(Data,Z)` | полный снапшот в фоне (манёвр, полосы с `LaneDirection`, камера, ETA, светофор) |
| H2 | `BaseGuidanceNotificationViewBuilder.setLanes(RemoteViews,List)` | диагностический зонд уведомления (id kind-картинок) |
| H3 | `SpeedLimitView.setSpeedLimit(String)` | ограничение скорости (G5), работает в обоих режимах |
| H4 | метод, бросающий `Internal error, application signature mismatch` | обход Passport-проверки подписи (без него приложение закрывается через ~2 с) |
| H5 | `LaneAndManeuverBalloonViewImpl.setItems`, `LaneBalloonViewImpl.setItems`, `ContextManeuverView.setLaneItems`, `StatusPanelImpl.setCurrentLanesContent` | полосы в foreground: балун у манёвра на карте и фиксированная панель в левом верхнем углу (источник помечается номером, чтобы «пусто» от одной вьюхи не гасило набор другой) |
| H6 | `ManeuverBalloonViewImpl` / `LaneAndManeuverBalloonViewImpl`: `setManeuverImage`, `setDistance`, `setNextRoadName` | манёвр и дистанция в foreground (оба балуна: в режиме «манёвр на карте» активен второй) |
| H7 | `ContextManeuverView.setManeuver` → `ManeuverAccessibilityTextId` | текущий манёвр точным enum, а не по id картинки |
| H8 | `g730.b` после `Windshield.addListener` | сохраняет ссылку на SDK-объект `Windshield` для опроса `getManeuovers()`/`getNearestLanes()` |
| PERM | `AndroidManifest.xml` | удаление `<permission>` Яндекса/др. (кроме `ru.yandex.yandexnavi.*`), иначе `INSTALL_FAILED_DUPLICATE_PERMISSION` при чужой подписи |

`HudBridge.smali` — injected-класс `ru.yandex.yandexnavi.hudbridge.HudBridge`.
Правила: только регистры v0..v15 (`.locals 14` в `onPanelData`), вызовы хуков —
`invoke-static/range`, любой сбой ловится и логируется, Навигатор не падает.

Формат payload (`d`, поля через `\u0001`, раскладка **v2 — 18 полей**): flag,
Action, distance, description, lanes, kinds, camera, etaDistance, etaTime,
arrival, progress, trafficSeconds, trafficSignal, nextAction, nextDistance,
nextLanes, nextKinds, timestamp. Полосы: ячейки `;`, направления `|`, тип полосы
— суффикс ячейки `:bus`, рекомендованное — `!` перед ячейкой. Отсутствие —
`""`/`"null"`, явное «полос нет» — `-`.

Раскладка живёт в одном месте — `onPanelData` в `HudBridge.smali`; остальные
эмиттеры (`onSpeedLimit`, полосовой broadcast) отправляют свои короткие
payload'ы с отдельными action-константами и эту таблицу не трогают. Приёмник
(`NaviModPayload`) выбирает смещения по длине: 18 полей — v2, 16 — прошлая
сборка мода, где после `nextDistance` сразу шёл timestamp.

Поля 6..9 заполняются так (задачи 7.1/7.2):

| Поле | Источник | Значение |
| --- | --- | --- |
| 6 `camera` | `Windshield.getActiveSpeedCameras()` → минимальное `getDistanceToCamera()` | метры, 1..5000; пусто = камеры нет |
| 7 `etaDistance` | `ContextEtaView.setDistanceLeft(String)` | строка Навигатора как есть («300 м») |
| 8 `etaTime` | `ContextEtaView.setTimeLeft(String)` | строка как есть («18 мин») |
| 9 `arrival` | `ContextEtaView.setArrivalTime(String)` | строка как есть («18:40») |
| 13/14 `nextAction`/`nextDistance` | `Windshield.getManoeuvres()` | следующий манёвр (G14) |
| 15/16 `nextLanes`/`nextKinds` | пока не заполняются: источник — следующий набор полос из SDK, задача 8.1 | приёмник читает пустое как «нет данных» |

Строки ETA не пересчитываются в мосте намеренно: второй форматтер разошёлся бы
с тем, что видит водитель на экране. Пересчёт в метры и секунды делает
приложение (`NaviModPayload`), потому что там уже живут парсеры «1,2 км» и
«18 мин» для уведомлений.

## 4. Защиты (проверено)

| Защита | Реакция | Обход |
| --- | --- | --- |
| Passport signature check | `System.exit(0)` через ~2 с | H4 |
| Яндекс signature-permissions | отказ установки | `[PERM]` |
| MapKit attestation (`MAPKIT_ATTESTED_KEY`) | не блокирует (карта работает) | не требуется |
| Play Integrity (библиотека в APK) | вызовов при старте не найдено | не требуется |
| CrashWatcher (`libcrash-watcher.so`) | на тампер не реагировал | не требуется |

Диагностика: `adb logcat -s YhudBridge` (мост), `adb logcat | grep -iE
'PassportRuntime|signature|System.exit'` (защита).

## 5. Сборка, подпись, установка

**Единственный поддерживаемый путь сборки — `toolchain/navi/build-apk.sh`.**
Он за один запуск прогоняет все шесть шагов по постоянному дереву
`toolchain/navi/src-full`, поэтому не требует 10-минутной декомпиляции стока.

`tools/NaviMod/build-mod.sh` — **устаревший** путь: он патчит мост H1–H5 через
`patch_nav.py` и для сборки мод-APK больше не используется (печатает баннер об
устаревании); оставлен для истории и совместимости.

| Шаг | Что делает |
| --- | --- |
| `[1/6] hooks` | `toolchain/navi/rebuild_hooks.sh` — снимает прежние инъекции и вставляет хуки заново по `toolchain/navi/src-full` |
| `[2/6] verify tree` | `toolchain/navi/verify_hooks.py --tree` — до сборки падает, если хелпер объявлен дважды, пропал или остался вызов несуществующей сигнатуры; называет метод |
| `[3/6] apktool b` | собирает `toolchain/navi/build/navi-unsigned.apk` из `src-full` |
| `[4/6] verify APK` | `verify_hooks.py --apk` через `dexdump`: в готовом dex каждый хелпер ровно один раз, `onUiLanes` только `(List,int)` |
| `[5/6] sign` | `toolchain/sign.sh` — zipalign + `apksigner sign` + `verify`, результат `toolchain/navi/build/navi-signed.apk` |
| `[6/6] install` | `pm uninstall -k` + `adb push` в `/data/local/tmp` + `pm install -r -d` + `pm grant` локаций |

```bash
# полный цикл: хуки → проверки → сборка → подпись → установка
toolchain/navi/build-apk.sh

# только сборка и подпись, без устройства
toolchain/navi/build-apk.sh --no-install

# быстрая пересборка: дерево src-full уже содержит актуальные инъекции
toolchain/navi/build-apk.sh --skip-hooks --no-install

# пропустить обе проверки (только для отладки самих патчеров)
toolchain/navi/build-apk.sh --skip-verify --no-install

# свой выходной файл
toolchain/navi/build-apk.sh --output /tmp/opencode/navi-signed.apk
```

Проверки можно запускать отдельно: `python3 toolchain/navi/verify_hooks.py
--tree toolchain/navi/src-full`, `--apk <файл.apk>` и `--self-test` (негативный
самотест на временной копии дерева: продублированная инъекция и удалённый
хелпер обязаны быть найдены).

Переменные окружения:

| Переменная | Назначение | По умолчанию |
| --- | --- | --- |
| `YHUD_TOOLCHAIN` | корень тулчейна | `<workspace>/toolchain` |
| `APKTOOL_JAR` | apktool | `$YHUD_TOOLCHAIN/bin/apktool.jar` |
| `JAVA_HOME` | JDK 17 для apktool/`keytool` | `$YHUD_TOOLCHAIN/jdk17` |
| `ADB` | adb | `$YHUD_TOOLCHAIN/android-sdk/platform-tools/adb`, иначе из `PATH` |
| `KEYSTORE` | ключ подписи | `$HOME/navi-mod.jks` |
| `DEXDUMP` | dexdump для проверки готового APK | `$YHUD_TOOLCHAIN/android-sdk/build-tools/35.0.0/dexdump` |

Нужен `python3`: на нём работают и патчеры (`rebuild_hooks.sh`), и
`verify_hooks.py`.

Пароль ключа в командной строке не появляется: `toolchain/sign.sh` читает его
из `/etc/my_agent/secrets.env` (переменная `apk_sign_key`) и передаёт
`apksigner` через `--ks-pass env:…`.

Источник APK — сток с устройства (`toolchain/navi/navi-stock.apk` уже лежит в
тулчейне):

```bash
adb shell pm path ru.yandex.yandexnavi
adb pull <путь>/base.apk navi.apk
```

Установка (большой APK рвёт прямой `adb install`; `-k` сохраняет данные и
офлайн-карты) — это шаг `[4/4]` скрипта, вручную то же самое:

```bash
adb shell pm uninstall -k ru.yandex.yandexnavi   # карты остаются
adb push navi-mod-signed.apk /data/local/tmp/navi.apk
adb shell pm install -r -d /data/local/tmp/navi.apk
adb shell pm grant ru.yandex.yandexnavi android.permission.ACCESS_FINE_LOCATION
adb shell pm grant ru.yandex.yandexnavi android.permission.ACCESS_COARSE_LOCATION
```

Офлайн-карты Навигатора лежат в `/sdcard/Android/data/ru.yandex.yandexnavi/files/mapkit`
(~1 ГБ). Обычный `adb uninstall` удаляет этот каталог, `pm uninstall -k` —
сохраняет; перед сменой подписи всегда использовать `-k` или делать
`adb pull` этого каталога.

Полностью с нуля (новая версия Навигатора): `apktool d -f -o src navi.apk`
(обязательно С ресурсами — иначе манифест остаётся бинарным и `[PERM]` не
применится) → `python3 tools/NaviMod/patch_nav.py --src src` →
`apktool b src -o out.apk` → `toolchain/sign.sh out.apk`. Полученное дерево и
становится новым `toolchain/navi/src-full`.

Ту же цепочку можно прогнать руками, без `build-apk.sh` (пароль подписи
передаётся только через `env:`, значение берётся из уже экспортированной
`apk_sign_key`):

```bash
B=toolchain/android-sdk/build-tools/35.0.0
java -jar toolchain/bin/apktool.jar b toolchain/navi/src-full \
    -o toolchain/navi/build/navi-unsigned.apk
"$B/zipalign" -p -f 4 toolchain/navi/build/navi-unsigned.apk \
    /tmp/opencode/navi-aligned.apk
"$B/apksigner" sign --ks "$KEYSTORE" --ks-key-alias <alias> \
    --ks-pass env:apk_sign_key --key-pass env:apk_sign_key \
    --v1-signing-enabled false --v2-signing-enabled true \
    --out toolchain/navi/build/navi-signed.apk /tmp/opencode/navi-aligned.apk
```

Проверка инъекций в готовом APK: `toolchain/navi/verify_hooks.py` (шаги
`[2/6]` и `[4/6]`) — ровно один экземпляр каждого хелпера моста, отсутствие
дублей методов и полей, отсутствие вызовов несуществующих сигнатур (включая
отозванный одноаргументный `onUiLanes(List)`).

Целевой пакет broadcast'ов — только телефонный flavor
`com.avashield.yandexhud.phone`.

## 6. Тестирование

```bash
# mock-GPS: маршрут и воспроизведение (запускать ДО открытия маршрута)
scripts/mock-route.sh start --from "55.707366,37.888799" --to "55.725249,37.827539"

# маршрут: mock-GPS + «Поехали» по UI-дереву + лог моста
tools/NaviMod/run-route-test.sh "55.707366,37.888799" "55.725249,37.827539"

# скриншоты экрана Навигатора вместе с логами моста (сверка «что на экране» ↔ payload)
tools/NaviMod/capture-lanes.sh /tmp/opencode/cap 10

# без мода — синтетические broadcast'ы (проверка приёмника приложения)
bash tools/NaviMod/send-test-broadcasts.sh
```

Deeplink открывается с явным пакетом (`am start ... -p ru.yandex.yandexnavi`),
иначе появляется выбор «Карты / Навигатор» и маршрут не стартует.

Признаки успеха: в логе `YhudBridge: speed limit: N` (H3) и полосы
(`ui src=N` + `panel broadcast v=h5 applied=True`). Данные в приложении видны в
`cache/navigation-probe.jsonl` (`Source: "navimod"`; при свёрнутом Навигаторе —
`"notification"`).

## 7. Подводные камни (все встречены)

1. `.implements` бывает без отступа; `setLanes` — `private final` (видимость не
   фиксировать).
2. Non-range инструкции dalvik — только v0..v15; параметры `p0/p1` в методе с
   `.locals 14` попадают на v14/v15.
3. Главный dex заполнен до 16-битного лимита ссылок — helper ставится в
   наименьший `smali_classesN`.
4. `apktool d -r` оставляет бинарный манифест → правка permission невозможна;
   нужна полная декомпиляция.
5. Смена подписи → `INSTALL_FAILED_DUPLICATE_PERMISSION` и Passport exit.
6. `adb install` 312 МБ обрывает USB — использовать `push` + `pm install`.
7. Постоянный тулчейн — `../toolchain` (dotnet+workload, jdk17, android-sdk,
   apktool, `navi/` с APK и декомпилятом Навигатора); `/tmp/opencode` — tmpfs,
   чистится при перезапуске сервера.
8. Чтобы mock-GPS не сбивался на реальную позицию, нужны офлайн-карты и
   выключенный Wi-Fi; экран — `svc power stayon true`.
9. Дубликат `.field` в классе моста → `VerifyError` → `NoClassDefFoundError` и
   падение Навигатора на первом хуке (`dedupe_fields.py` в `rebuild_hooks.sh`);
   примитивное поле пишется как `:I` без точки с запятой.
10. Полосы — событийные данные: без повторной отправки (keep-alive) панель
    гаснет по TTL приёмника, хотя в Навигаторе она есть.
11. Пустой список полос от SDK нельзя отправлять как «полос нет»: в этом режиме
    полосы рисуют вьюхи, и такой ответ гасит живой набор.
12. Панель полос в foreground — **два** режима (балун на карте и фиксированная
   панель), патчить оба.

## 8. Что осталось

Актуальное состояние требований (что сделано и что нет) — `NAVIMOD-STATUS.ru.md`.
Коротко:

- полосы в foreground требуют keep-alive: событие приходит только при смене
  разметки, а приёмник отпускает полосы по TTL (исправление внесено, не
  проверено на устройстве);
- полосы в фоне без уведомления — подписка `WindshieldListener.onLaneSignChanged`
  отдельным smali-классом;
- камера (G6) и остаток пути/времени (G8) — источник не подключён;
- следующий манёвр (G14) — проверить на повороте, где он отличается от текущего;
- G7 (дорожные события) из `NextRoadEventPresenter` — вторая очередь.
