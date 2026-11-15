# NaviMod — патч Яндекс.Навигатора как источник данных HUD

Модифицированный Яндекс.Навигатор шлёт **структурированные** навигационные данные
(манёвр, полосы, камера, ETA, светофор, ограничение скорости) в приложение
YandexHUD через broadcast — работает **и в фоне, и при активном приложении**,
в отличие от парсинга уведомления (только фон) и захвата экрана (нестабильно).

**Поддерживается только телефонная сборка приложения** —
`com.avashield.yandexhud.phone` (собирается `./scripts/build-phone.sh`). Мод
адресует broadcast'ы этому пакету; магнитольная сборка (`…headunit`) в контуре
NaviMod не используется.

## Состав

- `HudBridge.smali` — injected-класс `ru.yandex.yandexnavi.hudbridge.HudBridge`
  (шаблон, `@@PLACEHOLDER@@` заполняются патчером). Полностью fail-safe: любая
  ошибка логируется и гасится, Навигатор не может упасть из-за моста.
- `patch_nav.py` — версия-агностичный патчер: сам находит якоря по стабильным
  **необфусцированным** платформенным классам и вставляет вызовы моста.
- `build-mod.sh` — полный цикл: декомпиляция → патч → сборка → zipalign →
  подпись (подпись выполняет пользователь своим ключом).
- `send-test-broadcasts.sh` — синтетические broadcast'ы для проверки приёмника
  без установленного мода.

## Якоря (поиск по всем smali-файлам декомпилированного APK)

| ID | Якорь | Данные |
| --- | --- | --- |
| H1 | любой класс `implements com.yandex.navikit.ui.guidance.background_guidance_panel.BackgroundGuidancePanelDataHandler`, метод `onUpdated(Data, Z)` | полный снапшот: манёвр (Action, дистанция, описание), полосы (рекомендованная + вторичные `LaneDirection`, kind-картинки), камера, ETA (дистанция/время/время прибытия), прогресс маршрута, светофор |
| H2 | `BaseGuidanceNotificationViewBuilder.setLanes(RemoteViews, List<LaneItem>)` | диагностический зонд уведомления (лог kind-картинок) |
| H3 | `ru.yandex.yandexnavi.ui.guidance.speed.SpeedLimitView.setSpeedLimit(String)` | ограничение скорости (G5) |
| H4 | метод, бросающий `Internal error, application signature mismatch` (Passport release-проверка подписи) | обход проверки: без него мод закрывается через ~2 с |
| H5 | `LaneBalloonViewImpl.setItems(List)` и `StatusPanelImpl.setCurrentLanesContent(List)` | полосы **при активном Навигаторе** в обоих режимах: балун у манёвра на карте и фиксированная панель в левом верхнем углу. `LaneItem` несёт drawable-id (`context_lane_right90_large`), по имени ресурса восстанавливаются направления и класс полосы |

Пайплайн H1 — общий для уведомления и Android Auto, питается от native-движка,
поэтому данные текут и когда Навигатор свёрнут, и когда на переднем плане
(проверяемые на 27.0.2 источники; runtime-проверка на 31.1.5 — см. «Проверка»).
Скорость (текущая) не патчится: HUD берёт её из CAN по спеке (G9 `speed` —
informational). Дорожные события G7 — вторая очередь (`NextRoadEventPresenter`).

## Применение

Короткий путь — один скрипт (декомпиляция → патч → сборка → подпись):

```bash
cd YandexHUD/tools/NaviMod
YHUD_KEYSTORE=~/navi-mod.jks YHUD_STOREPASS='<пароль>' \
    ./build-mod.sh ../../../toolchain/navi/navi-stock.apk
```

Шаги вручную:

```bash
# 1. Вытащить установленный APK (или скачать base-версию той же версии!)
adb shell pm path ru.yandex.yandexnavi
adb pull <путь>/base.apk navi-X.Y.Z.apk

# 2. Декомпилировать вместе с ресурсами: манифест должен остаться текстовым,
#    иначе патчер не сможет убрать конфликтующие permission-декларации
java -jar apktool.jar d -f -o src-XYZ navi-X.Y.Z.apk

# 3. Патчить (цель — телефонная сборка, значение по умолчанию)
python3 patch_nav.py --src src-XYZ --mod-version yhud-1.0.0-naviX.Y.Z

# 4. Пересобрать, выровнять, подписать (ключ свой)
java -jar apktool.jar b src-XYZ -o navi-mod.apk
zipalign -f 4 navi-mod.apk navi-mod-aligned.apk   # build-tools
apksigner sign --ks <keystore> --ks-key-alias navimod --out navi-mod-signed.apk navi-mod-aligned.apk

# 5. Удалить стоковый и установить мод
adb uninstall ru.yandex.yandexnavi
adb install -r navi-mod-signed.apk
```

Требования: `apktool` (использовался 2.12.1), JDK 17+, `zipalign`/`apksigner`
из Android build-tools. Сборка занимает несколько минут (APK ~300 МБ, 16 dex).

Ссылка на образец полного toolchain (скрипты сборки/подписи, обходы):
`https://github.com/maxim-saplin/ynavi-zee` (features/patches, `scripts`).

## Контракт broadcast

Действия (по умолчанию, меняются ключами патчера):

- `ru.yandex.yandexnavi.hud.GUIDANCE_PANEL` — снапшот
- `ru.yandex.yandexnavi.hud.SPEED_LIMIT` — ограничение скорости

Приёмник должен задать `android:exported="true"` для receiver'а (отправитель —
другой пакет) и фильтр на действия. Интенты всегда `setPackage(target)`.

### GUIDANCE_PANEL

Extras: `d` — поля через `\u0001` (0x01), `v` — метка версии мода.

Порядок полей `d` (отсутствующее значение = `"null"` или `""`):

| # | Поле | Пример |
| --- | --- | --- |
| 0 | флаг freshness (arg p2) | `1` |
| 1 | манёвр: имя enum `Action` | `RIGHT`, `ENTER_ROUNDABOUT`, `FINISH`, `UNKNOWN` |
| 2 | дистанция до манёвра (строка Навигатора) | `150 м`, `1,2 км` |
| 3 | описание манёвра (строка) | `на Проспект Мира` |
| 4 | полосы: ячейки через `;`; направления через `\|`; рекомендованное первое с префиксом `!` | `!RIGHT;LEFT\|STRAIGHT;STRAIGHT` |
| 5 | kind-картинки ячеек (ResourceId.internalId), через `;` | `lane_kind_bus;null;...` |
| 6 | камера (строка дистанции) | `350 м` |
| 7 | ETA остаток дистанции | `12 км` |
| 8 | ETA остаток времени | `18 мин` |
| 9 | время прибытия | `18:40` |
| 10 | прогресс маршрута (Double.toString) | `0.34` |
| 11 | светофор: секунды | `8` |
| 12 | светофор: сигнал (enum `Signal`) | `GREEN` |
| 13 | System.currentTimeMillis() | `1763111111111` |

`Action`/`LaneDirection`/`Signal` — публичные enum NaviKit MapKit
(`com.yandex.mapkit.directions.driving.*`, `...traffic_lights.Signal`);
полный список значений фиксирован SDK и стабилен между версиями.

### SPEED_LIMIT

Extras: `v` — строка ограничения как показано в UI (`"60"`, `"60 км/ч"`),
`mod` — метка версии. Телефонная сторона парсит число → G5 (5..200 км/ч).

## Маппинг в протокол (реализовано на телефонной стороне)

- Поле 1 `Action` → G1 `kind` (1..12 по `maneuver_kind`), поле 2 → `distance_m`
  (парсить строку: км→м, запятая/точка, NBSP; «на месте»/`0` → 0).
- Поле 4 → G12 (`mask` по битам 6.7 спеки: `STRAIGHT_AHEAD`→bit0,
  `LEFT45`→bit1, `LEFT90`→bit2, `LEFT135`→bit3, `LEFT180`→bit4,
  `RIGHT45`→bit5, `RIGHT90`→bit6, `RIGHT135`→bit7, `RIGHT180`→bit8,
  `LEFT_SHIFT`→bit9, `RIGHT_SHIFT`→bit10, `LEFT_FROM_RIGHT`→bit11,
  `RIGHT_FROM_LEFT`→bit12); рекомендованная = бит 7 флагов; поле 5 → kind
  (0..4, парсить id картинки, Unknown → regular); при простых ячейках без
  kind можно ужимать до G2 (правило 7.1.13).
- Поле 6 → G6 (парсить метры), 7..9 → G8 (в секунды/метры), 10 — опционально
  диагностика, 11..12 — резерв, 13 — наблюдаемое время (не clockSync).
- SPEED_LIMIT → G5.
- Приоритет с существующими источниками (уведомление/экран) — новый мост
  становится источником «navi-mod» и перекрывает их, пока свеж (G10 `source`
  → новое значение добавляется аддитивно в конец enum при согласовании).
- Частота: broadcast'ы идут только при обновлении данных native-движка;
  телефонная сторона выдерживает период ~750 мс (правило 7.1.2) и TTL 5 с.

## Проверка (runtime, после установки)

```bash
adb install -r navi-mod-signed.apk
# запуск маршрута с полосами и камерами, затем:
adb logcat -s YhudBridge          # тело payload'а и ошибки моста
```

Без мода ресивер можно проверить синтетическими broadcast'ами — тот же формат:

```bash
bash tools/NaviMod/send-test-broadcasts.sh   # манёвр Right 150 м + полосы + камера + ETA + 60 км/ч
```

При запущенном приложении и включённом `probe_navigation` состояния с
`Source:"navimod"` появятся в `cache/navigation-probe.jsonl` (проверено на
SM-G973F: полный сквозной проход — ресивер → BridgeHub → кодировщик).

Телефонная сторона (в APK, готово и покрыто тестами):

- `NaviModReceiver` — динамический exported-ресивер в `HudService` на действия
  `ru.yandex.yandexnavi.hud.GUIDANCE_PANEL` / `SPEED_LIMIT`;
- `NaviModPayload` — разбор payload'а: `Action` → внутренние метки манёвра
  (`LEFT`→`Left`, `ENTER_ROUNDABOUT`→`Roundabout` и т.д.), строки дистанций
  (`150 м`, `1,2 км`, `1 км 500 м`) → метры, ETA (`1 ч 20 мин`) → секунды,
  полосы (`!RIGHT90;LEFT90|STRAIGHT_AHEAD...` + kind-картинки) → промежуточная
  грамматика (`R!,L+S,S:bus`) → G12/G2;
- `BridgeHub` отдаёт мод-снапшот, пока он свеж (TTL 3 с; ограничение скорости
  из отдельного broadcast'а — TTL 10 с), иначе — прежние источники экран/уведомление.

## Подпись и установка

Мод-APK подписан **не тем ключом**, что стоковый Навигатор, поэтому установить
его «поверх» нельзя: сначала удалить стоковый (`adb uninstall
ru.yandex.yandexnavi`). Вместе с ним пропадут настройки и история Навигатора
(офлайн-карты во внешней памяти обычно остаются). После установки мода Google
Play больше не сможет обновлять Навигатор — автообновление лучше отключить.

### 1. Создать ключ (один раз)

```bash
keytool -genkeypair -v \
  -keystore ~/navi-mod.jks \
  -alias navimod \
  -keyalg RSA -keysize 2048 -validity 10000 \
  -dname "CN=YHUD NaviMod, O=YHUD, C=RU"
```

`keytool` спросит пароль хранилища (минимум 6 символов). Отдельный пароль
ключа не нужен: начиная с JDK 18 он равен паролю хранилища, если не задан
`-keypass`. Сохраните keystore и пароль: **обновления мода возможны только этим
же ключом**, иным ключом APK поверх установленного не встанет.

### 2. Собрать и подписать

```bash
cd YandexHUD/tools/NaviMod

YHUD_KEYSTORE=~/navi-mod.jks \
YHUD_STOREPASS='<пароль хранилища>' \
./build-mod.sh ../../../toolchain/navi/navi-stock.apk
```

`YHUD_ALIAS` не обязателен — скрипт сам берёт первый `PrivateKeyEntry`
(наш — `navimod`) и проверяет пароль до начала сборки. `YHUD_KEYPASS` нужен,
только если пароль ключа отличается от пароля хранилища. Скрипт выполнит
декомпиляцию, патч (цель — `com.avashield.yandexhud.phone`), сборку, `zipalign`,
подпись и `apksigner verify`. Результат: `navi-mod-navi-31.1.5-signed.apk`
рядом с исходным APK.

### 3. Ручной вариант (без скрипта)

```bash
WORK=$(mktemp -d)
java -jar ../../../toolchain/bin/apktool.jar d -r -f -o "$WORK/src" navi-31.1.5.apk
python3 patch_nav.py --src "$WORK/src" --target-package com.avashield.yandexhud.phone
java -Xmx4g -jar ../../../toolchain/bin/apktool.jar b "$WORK/src" -o "$WORK/unsigned.apk"

BT=../../../toolchain/android-sdk/build-tools/35.0.0
"$BT/zipalign" -p 4 "$WORK/unsigned.apk" "$WORK/aligned.apk"
"$BT/apksigner" sign --ks ~/navi-mod.jks --ks-key-alias navimod \
  --out navi-mod-signed.apk --v1-signing-enabled false --v2-signing-enabled true \
  "$WORK/aligned.apk"
"$BT/apksigner" verify --print-certs navi-mod-signed.apk
```

`--v1-signing-enabled false` безопасно: минимальный SDK Навигатора — 26, а v2
обязателен и достаточен начиная с Android 7.

### 4. Установка

```bash
adb uninstall ru.yandex.yandexnavi          # снимает стоковый Навигатор и его данные
adb install -r navi-mod-navi-31.1.5-signed.apk
adb shell dumpsys package ru.yandex.yandexnavi | grep -m2 versionName
```

Проверка данных на HUD: запустить маршрут с полосами и смотреть

```bash
adb logcat -s YhudBridge
```

### 5. Откат

```bash
adb uninstall ru.yandex.yandexnavi
adb install-multiple <стоковый base.apk>        # или установка из Google Play
```

### Диагностика

| Ошибка | Причина |
| --- | --- |
| `INSTALL_FAILED_UPDATE_INCOMPATIBLE` | не удалён стоковый APK (другая подпись) |
| `INSTALL_FAILED_VERSION_DOWNGRADE` | устанавливается более старая версия; сначала `adb uninstall` |
| `INSTALL_FAILED_DUPLICATE_PERMISSION` | мод объявляет Яндекс-permission, которым владеет другое приложение (`searchplugin` и т.п.); патчер убирает такие декларации — собирайте из полной декомпиляции (без `-r`) |
| `apksigner: Unsupported class file major version` | старый JDK; `export JAVA_HOME=$PWD/../../../toolchain/jdk17` |
| `alias not found` в скрипте | неверный `YHUD_ALIAS` или пароль хранилища |
| Навигатор не видит HUD-данные | на телефоне установлена не телефонная сборка; нужен `com.avashield.yandexhud.phone` |

## Известные ловушки apktool-сборки 31.1.5 (обойдены в патчере)

1. `.implements` в декомпиляте бывает без отступа — якорь ищется regex'ом.
2. `setLanes` может быть `private final` — видимость не фиксируется.
3. Non-range инструкции dalvik адресуют только v0..v15: `HudBridge.onPanelData`
   написан под `.locals 14`, хуки внедряются как `invoke-static/range`.
4. Основной dex обычно заполнен до 16-битного лимита ссылок; добавление
   ~50 ссылок моста роняет `apktool b` (`Unsigned short value out of range`).
   Патчер ставит `HudBridge` в наименьший `smali_classesN` (542 файла в 31.1.5).
5. Цель broadcast'ов — только телефонная сборка `com.avashield.yandexhud.phone`;
   это значение по умолчанию в патчере и скрипте.
6. Стоковый Навигатор объявляет signature-permission'ы Яндекса и Samsung
   (`com.yandex.permission.READ_CREDENTIALS`, `AM_COMMUNICATION`,
   `com.samsung.android.mapsagent.permission.READ_APP_INFO`). С чужим ключом
   повторно объявить их нельзя — установка падает с
   `INSTALL_FAILED_DUPLICATE_PERMISSION`, если имя уже занято (`searchplugin`).
   Патчер удаляет все декларации `<permission>`, кроме собственного
   пространства `ru.yandex.yandexnavi.` (внутренний
   `DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION`), и требует текстовый манифест,
   то есть декомпиляцию без `-r`.
7. **Главное:** подпись чужим ключом ломает release-проверку Яндекс.Паспорта —
   приложение через ~2 с закрывается (`System.exit(0)`) с логом
   `PassportRuntime: Passport initial error: … application signature mismatch`.
   Хук H4 (`[H4] patched`) делает метод, бросающий эту ошибку, пустым
   (`return-void`); якорь — сама строка сообщения, имена классов обфусцированы и
   меняются между версиями. Без H4 мод не запускается.
   Лечение: `--no-passport-guard` отключает обход — только для диагностики.
8. **H1 не работает при развёрнутом Навигаторе.** Фоновая панель
   (`BackgroundGuidancePanelDataHandler.onUpdated`) обновляется только когда
   Навигатор свёрнут — её кормит уведомление/Android Auto. В foreground полосы
   идут через UI: H5 патчит обе реализации — `LaneBalloonViewImpl.setItems`
   (балун у манёвра на карте) и `StatusPanelImpl.setCurrentLanesContent`
   (фиксированная панель в левом верхнем углу), поэтому режим отображения
   манёвра значения не имеет. Данные там —
   drawable-id (`context_lane_right90_large`, `context_lane_straightahead_large`,
   `context_lane_tram_icon_large`, `mapkit_styling_automotive_context_lane_*`),
   поэтому телефон восстанавливает направление и класс по фрагментам имени
   (`NaviModPayload.MapDirectionId`). Ограничение скорости (H3) работает в обоих
   режимах, фоновая панель (H1) — при свёрнутом Навигаторе.

## Ограничения

- Мод заточен под конкретную версию APK (пересборка для каждой новой версии
  Навигатора; якоря стабильны, обфусцированные классы вокруг не трогаем).
- Broadcast'ы из native-пайплайна приходят при обновлении; «нет данных» не
  отличается от «не пришло» — телефонная сторона гасит по TTL как обычно.
- `Action` не несёт `roundabout exit` (G11) — пока из экрана/уведомления.
- Приватность: в payload строка описания манёвра может содержать имя улицы —
  она уже разрешена (G3/G4, тексты в v1 хранятся и не выводятся).
