.class public Lru/yandex/yandexnavi/hudbridge/HudBridge;
.super Ljava/lang/Object;
.source "HudBridge.java"

# YandexHUD bridge: broadcasts guidance data (maneuver, lanes, camera, ETA,
# traffic light, speed limit) to the HUD companion app. Injected by
# tools/NaviMod/patch_nav.py; @@PLACEHOLDER@@ values are rewritten at patch time.
# Every entry point is fail-safe: any error is logged and swallowed so the
# Navigator can never crash because of the bridge.
#
# Register discipline: non-range dalvik instructions can only address
# registers v0..v15, so onPanelData uses .locals 14 and the params (p0/p1)
# land on v14/v15. Hooks call the bridge with invoke-static/range.


# static fields
.field private static final ACTION_PANEL:Ljava/lang/String;

.field private static final ACTION_SPEED_LIMIT:Ljava/lang/String;

.field private static final MOD_VERSION:Ljava/lang/String;

.field private static final TAG:Ljava/lang/String;

.field private static final TARGET_PACKAGE:Ljava/lang/String;


# direct methods
.method static constructor <clinit>()V
    .locals 1

    const-string v0, "@@MOD_VERSION@@"

    sput-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->MOD_VERSION:Ljava/lang/String;

    const-string v0, "YhudBridge"

    sput-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->TAG:Ljava/lang/String;

    const-string v0, "@@TARGET_PACKAGE@@"

    sput-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->TARGET_PACKAGE:Ljava/lang/String;

    const-string v0, "@@ACTION_PANEL@@"

    sput-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ACTION_PANEL:Ljava/lang/String;

    const-string v0, "@@ACTION_SPEED_LIMIT@@"

    sput-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ACTION_SPEED_LIMIT:Ljava/lang/String;

    return-void
.end method

.method public constructor <init>()V
    .locals 0

    invoke-direct {p0}, Ljava/lang/Object;-><init>()V

    return-void
.end method

# ---------------------------------------------------------------------------
# Hook 1 (H1): called at the top of every implementation of
#   BackgroundGuidancePanelDataHandler.onUpdated(Data, Z)
# Payload "d", fields separated by \\u0001:
#   0  flag (p2, 0/1)
#   1  maneuver action enum name
#   2  maneuver distance string
#   3  maneuver description string
#   4  lanes: cells joined with ';', directions joined with '|',
#      recommended direction first and prefixed with '!'
#   5  lane kind image internal ids, ';' joined, aligned with cells
#   6  camera distance string
#   7  eta distanceLeft string
#   8  eta timeLeft string
#   9  eta arrivalTime string
#  10  route progress (Double.toString or "null")
#  11  traffic light secondsLeft
#  12  traffic light signal enum name
#  13  System.currentTimeMillis()
# ---------------------------------------------------------------------------
.method public static onPanelData(Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelData;Z)V
    .locals 14

    :try_start_body
    new-instance v0, Ljava/lang/StringBuilder;

    invoke-direct {v0}, Ljava/lang/StringBuilder;-><init>()V

    # field 0: flag
    if-eqz p1, :flag_0

    const-string v1, "1"

    goto :flag_done

    :flag_0
    const-string v1, "0"

    :flag_done
    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # event
    invoke-virtual {p0}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelData;->getEvent()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEvent;

    move-result-object v2

    # field 1: maneuver action
    const-string v4, ""

    if-eqz v2, :man_done

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEvent;->getManeuver()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelManeuverData;

    move-result-object v3

    if-eqz v3, :man_done

    invoke-virtual {v3}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelManeuverData;->getAction()Lcom/yandex/mapkit/directions/driving/Action;

    move-result-object v5

    if-eqz v5, :man_done

    invoke-virtual {v5}, Lcom/yandex/mapkit/directions/driving/Action;->name()Ljava/lang/String;

    move-result-object v4

    :man_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 2: maneuver distance
    const-string v4, ""

    if-eqz v2, :man_dist_done

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEvent;->getManeuver()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelManeuverData;

    move-result-object v3

    if-eqz v3, :man_dist_done

    invoke-virtual {v3}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelManeuverData;->getDistance()Ljava/lang/String;

    move-result-object v4

    :man_dist_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 3: maneuver description
    const-string v4, ""

    if-eqz v2, :man_desc_done

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEvent;->getManeuver()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelManeuverData;

    move-result-object v3

    if-eqz v3, :man_desc_done

    invoke-virtual {v3}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelManeuverData;->getDescription()Ljava/lang/String;

    move-result-object v4

    :man_desc_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 4..5: lanes
    const-string v4, ""

    if-eqz v2, :lanes_empty

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEvent;->getLanes()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLanesData;

    move-result-object v5

    if-eqz v5, :lanes_empty

    invoke-virtual {v5}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLanesData;->getLanes()Ljava/util/List;

    move-result-object v6

    if-eqz v6, :lanes_empty

    new-instance v11, Ljava/lang/StringBuilder;

    invoke-direct {v11}, Ljava/lang/StringBuilder;-><init>()V

    new-instance v12, Ljava/lang/StringBuilder;

    invoke-direct {v12}, Ljava/lang/StringBuilder;-><init>()V

    invoke-interface {v6}, Ljava/util/List;->iterator()Ljava/util/Iterator;

    move-result-object v7

    :lanes_loop
    invoke-interface {v7}, Ljava/util/Iterator;->hasNext()Z

    move-result v1

    if-eqz v1, :lanes_built

    invoke-interface {v7}, Ljava/util/Iterator;->next()Ljava/lang/Object;

    move-result-object v8

    check-cast v8, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneItem;

    # recommended (highlighted) direction first, '!' prefix
    invoke-virtual {v8}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneItem;->getHighlightedLane()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneWithSize;

    move-result-object v9

    if-eqz v9, :cell_dirs_done

    invoke-virtual {v9}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneWithSize;->getLane()Lcom/yandex/mapkit/directions/driving/LaneDirection;

    move-result-object v10

    if-eqz v10, :cell_dirs_done

    const/16 v1, 0x21

    invoke-virtual {v11, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v11

    invoke-virtual {v10}, Lcom/yandex/mapkit/directions/driving/LaneDirection;->name()Ljava/lang/String;

    move-result-object v1

    invoke-static {v1}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v1

    invoke-virtual {v11, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v11

    :cell_dirs_done
    # secondary (allowed) directions, '|' separated
    invoke-virtual {v8}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneItem;->getSecondaryLanes()Ljava/util/List;

    move-result-object v6

    if-eqz v6, :cell_kind_done

    invoke-interface {v6}, Ljava/util/List;->iterator()Ljava/util/Iterator;

    move-result-object v13

    :sec_loop
    invoke-interface {v13}, Ljava/util/Iterator;->hasNext()Z

    move-result v1

    if-eqz v1, :cell_kind_done

    invoke-interface {v13}, Ljava/util/Iterator;->next()Ljava/lang/Object;

    move-result-object v9

    check-cast v9, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneWithSize;

    invoke-virtual {v9}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneWithSize;->getLane()Lcom/yandex/mapkit/directions/driving/LaneDirection;

    move-result-object v10

    if-eqz v10, :sec_loop

    const/16 v1, 0x7c

    invoke-virtual {v11, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v11

    invoke-virtual {v10}, Lcom/yandex/mapkit/directions/driving/LaneDirection;->name()Ljava/lang/String;

    move-result-object v1

    invoke-static {v1}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v1

    invoke-virtual {v11, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v11

    goto :sec_loop

    :cell_kind_done
    # lane kind image internal id (best effort)
    invoke-virtual {v8}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelLaneItem;->getLaneKindImage()Lcom/yandex/navikit/resources/ResourceId;

    move-result-object v9

    if-eqz v9, :kind_next

    invoke-virtual {v9}, Lcom/yandex/navikit/resources/ResourceId;->getInternalId()Ljava/lang/String;

    move-result-object v10

    invoke-static {v10}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v10

    invoke-virtual {v12, v10}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v12

    :kind_next
    const/16 v1, 0x3b

    invoke-virtual {v11, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v11

    invoke-virtual {v12, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v12

    goto :lanes_loop

    :lanes_built
    invoke-virtual {v11}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v12}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v5

    goto :lanes_send

    :lanes_empty
    const-string v4, ""

    const-string v5, ""

    :lanes_send
    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    invoke-virtual {v0, v5}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 6: camera
    const-string v4, ""

    if-eqz v2, :cam_done

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEvent;->getCamera()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelCameraData;

    move-result-object v5

    if-eqz v5, :cam_done

    invoke-virtual {v5}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelCameraData;->getDistance()Ljava/lang/String;

    move-result-object v4

    :cam_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # eta
    const/4 v5, 0x0

    invoke-virtual {p0}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelData;->getEta()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEtaData;

    move-result-object v5

    const/4 v6, 0x0

    if-eqz v5, :eta_done

    invoke-virtual {v5}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEtaData;->getEtaInfo()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/EtaInfo;

    move-result-object v6

    :eta_done
    # field 7: eta distanceLeft
    const-string v4, ""

    if-eqz v6, :eta_dist_done

    invoke-virtual {v6}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/EtaInfo;->getDistanceLeft()Ljava/lang/String;

    move-result-object v4

    :eta_dist_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 8: eta timeLeft
    const-string v4, ""

    if-eqz v6, :eta_time_done

    invoke-virtual {v6}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/EtaInfo;->getTimeLeft()Ljava/lang/String;

    move-result-object v4

    :eta_time_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 9: eta arrivalTime
    const-string v4, ""

    if-eqz v6, :eta_arr_done

    invoke-virtual {v6}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/EtaInfo;->getArrivalTime()Ljava/lang/String;

    move-result-object v4

    :eta_arr_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 10: progress
    const/4 v6, 0x0

    if-eqz v5, :prog_done

    invoke-virtual {v5}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelEtaData;->getProgress()Ljava/lang/Double;

    move-result-object v6

    :prog_done
    invoke-static {v6}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ns(Ljava/lang/Object;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # traffic light
    const/4 v5, 0x0

    invoke-virtual {p0}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelData;->getTrafficLight()Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelTrafficLightData;

    move-result-object v5

    const/4 v6, 0x0

    if-eqz v5, :tl_done

    invoke-virtual {v5}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelTrafficLightData;->getSecondsLeft()Ljava/lang/Integer;

    move-result-object v6

    :tl_done
    # field 11: seconds left
    invoke-static {v6}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ns(Ljava/lang/Object;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 12: signal name
    const-string v4, ""

    if-eqz v5, :tl_sig_done

    invoke-virtual {v5}, Lcom/yandex/navikit/ui/guidance/background_guidance_panel/BackgroundGuidancePanelTrafficLightData;->getSignal()Lcom/yandex/mapkit/directions/traffic_lights/Signal;

    move-result-object v6

    if-eqz v6, :tl_sig_done

    invoke-virtual {v6}, Lcom/yandex/mapkit/directions/traffic_lights/Signal;->name()Ljava/lang/String;

    move-result-object v4

    :tl_sig_done
    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    const/16 v1, 0x1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v0

    # field 13: timestamp
    invoke-static {}, Ljava/lang/System;->currentTimeMillis()J

    move-result-wide v6

    invoke-static {v6, v7}, Ljava/lang/Long;->valueOf(J)Ljava/lang/Long;

    move-result-object v6

    invoke-static {v6}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ns(Ljava/lang/Object;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v0, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    invoke-virtual {v0}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v4

    # send
    new-instance v5, Landroid/content/Intent;

    sget-object v6, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ACTION_PANEL:Ljava/lang/String;

    invoke-direct {v5, v6}, Landroid/content/Intent;-><init>(Ljava/lang/String;)V

    const-string v6, "d"

    invoke-virtual {v5, v6, v4}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;

    sget-object v4, Lru/yandex/yandexnavi/hudbridge/HudBridge;->MOD_VERSION:Ljava/lang/String;

    const-string v6, "v"

    invoke-virtual {v5, v6, v4}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;

    invoke-static {v5}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->send(Landroid/content/Intent;)V
    :try_end_body
    .catch Ljava/lang/Throwable; {:try_start_body .. :try_end_body} :catch_body

    return-void

    :catch_body
    move-exception v0

    invoke-virtual {v0}, Ljava/lang/Throwable;->toString()Ljava/lang/String;

    move-result-object v0

    new-instance v1, Ljava/lang/StringBuilder;

    invoke-direct {v1}, Ljava/lang/StringBuilder;-><init>()V

    const-string v2, "onPanelData failed: "

    invoke-virtual {v1, v2}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v1

    invoke-virtual {v1, v0}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v1

    invoke-virtual {v1}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v0

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    return-void
.end method

# ---------------------------------------------------------------------------
# Hook 3 (H3): called from SpeedLimitView.setSpeedLimit(String) implementations.
# ---------------------------------------------------------------------------
.method public static onSpeedLimit(Ljava/lang/String;)V
    .locals 4

    :try_start_0
    new-instance v0, Ljava/lang/StringBuilder;

    invoke-direct {v0}, Ljava/lang/StringBuilder;-><init>()V

    const-string v1, "speed limit: "

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    invoke-virtual {v0, p0}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    invoke-virtual {v0}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v0

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    new-instance v0, Landroid/content/Intent;

    sget-object v1, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ACTION_SPEED_LIMIT:Ljava/lang/String;

    invoke-direct {v0, v1}, Landroid/content/Intent;-><init>(Ljava/lang/String;)V

    const-string v1, "v"

    invoke-static {p0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v2

    invoke-virtual {v0, v1, v2}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;

    sget-object v1, Lru/yandex/yandexnavi/hudbridge/HudBridge;->MOD_VERSION:Ljava/lang/String;

    const-string v2, "mod"

    invoke-virtual {v0, v2, v1}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->send(Landroid/content/Intent;)V
    :try_end_0
    .catch Ljava/lang/Throwable; {:try_start_0 .. :try_end_0} :catch_0

    return-void

    :catch_0
    move-exception v0

    const-string v0, "onSpeedLimit failed"

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    return-void
.end method

# ---------------------------------------------------------------------------
# Hook 2 (H2): diagnostic probe at BaseGuidanceNotificationViewBuilder.setLanes.
# Logs lane item image ids so the lane-kind id format can be discovered at
# runtime. No broadcast (the notification path carries no direction enums).
# ---------------------------------------------------------------------------
.method public static onNotificationLanes(Ljava/util/List;)V
    .locals 6

    :try_start_0
    new-instance v0, Ljava/lang/StringBuilder;

    invoke-direct {v0}, Ljava/lang/StringBuilder;-><init>()V

    const-string v1, "notif lanes: "

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    if-eqz p0, :items_null

    invoke-interface {p0}, Ljava/util/List;->size()I

    move-result v1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(I)Ljava/lang/StringBuilder;

    move-result-object v0

    goto :items_done

    :items_null
    const-string v1, "null"

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    :items_done
    invoke-virtual {v0}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v0

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    if-eqz p0, :catch_ret

    invoke-interface {p0}, Ljava/util/List;->iterator()Ljava/util/Iterator;

    move-result-object v0

    :probe_loop
    invoke-interface {v0}, Ljava/util/Iterator;->hasNext()Z

    move-result v1

    if-eqz v1, :catch_ret

    invoke-interface {v0}, Ljava/util/Iterator;->next()Ljava/lang/Object;

    move-result-object v2

    check-cast v2, Lcom/yandex/navikit/ui/guidance/context/LaneItem;

    new-instance v3, Ljava/lang/StringBuilder;

    invoke-direct {v3}, Ljava/lang/StringBuilder;-><init>()V

    const-string v1, "  item kind="

    invoke-virtual {v3, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v3

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/context/LaneItem;->getLaneKindImage()Lcom/yandex/navikit/resources/ResourceId;

    move-result-object v4

    if-eqz v4, :probe_no_kind

    invoke-virtual {v4}, Lcom/yandex/navikit/resources/ResourceId;->getInternalId()Ljava/lang/String;

    move-result-object v1

    invoke-static {v1}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v1

    goto :probe_kind

    :probe_no_kind
    const-string v1, "null"

    :probe_kind
    invoke-virtual {v3, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v3

    const-string v1, " primary="

    invoke-virtual {v3, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v3

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/context/LaneItem;->getHighlightedLaneImage()Lcom/yandex/navikit/resources/ResourceId;

    move-result-object v4

    if-eqz v4, :probe_no_primary

    invoke-virtual {v4}, Lcom/yandex/navikit/resources/ResourceId;->getInternalId()Ljava/lang/String;

    move-result-object v1

    invoke-static {v1}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v1

    goto :probe_primary

    :probe_no_primary
    const-string v1, "null"

    :probe_primary
    invoke-virtual {v3, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v3

    const-string v1, " secondary="

    invoke-virtual {v3, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v3

    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/context/LaneItem;->getSecondaryLanesImages()Ljava/util/List;

    move-result-object v5

    if-eqz v5, :probe_no_secondary

    invoke-interface {v5}, Ljava/util/List;->size()I

    move-result v1

    goto :probe_secondary

    :probe_no_secondary
    const/4 v1, 0x0

    :probe_secondary
    invoke-virtual {v3, v1}, Ljava/lang/StringBuilder;->append(I)Ljava/lang/StringBuilder;

    move-result-object v3

    invoke-virtual {v3}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v1

    invoke-static {v1}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    goto :probe_loop

    :catch_ret
    :try_end_0
    .catch Ljava/lang/Throwable; {:try_start_0 .. :try_end_0} :catch_0

    return-void

    :catch_0
    move-exception v0

    const-string v0, "onNotificationLanes failed"

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    return-void
.end method

# ---------------------------------------------------------------------------
# Hook 5 (H5): called from the in-app lane balloon
#   LaneBalloonViewImpl.setItems(List<LaneItem>)
# The foreground Navigator never refreshes the background guidance panel (H1),
# so lanes are taken from the visible balloon. LaneItem carries drawable ids
# only; the id names encode the direction (context_lane_left45_large, ...) and
# the lane class (context_lane_tram_icon_large, ...), so the phone side maps
# them back. Payload uses the H1 field order (0..13) with fields 4/5 filled.
# ---------------------------------------------------------------------------
.method public static onUiLanes(Ljava/util/List;)V
    .locals 13

    :try_start_ui
    invoke-static {p0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->logList(Ljava/util/List;)V

    if-eqz p0, :ui_empty

    invoke-interface {p0}, Ljava/util/List;->isEmpty()Z

    move-result v0

    if-eqz v0, :ui_empty

    new-instance v10, Ljava/lang/StringBuilder;

    invoke-direct {v10}, Ljava/lang/StringBuilder;-><init>()V

    new-instance v11, Ljava/lang/StringBuilder;

    invoke-direct {v11}, Ljava/lang/StringBuilder;-><init>()V

    invoke-interface {p0}, Ljava/util/List;->iterator()Ljava/util/Iterator;

    move-result-object v1

    :ui_loop
    invoke-interface {v1}, Ljava/util/Iterator;->hasNext()Z

    move-result v0

    if-eqz v0, :ui_built

    invoke-interface {v1}, Ljava/util/Iterator;->next()Ljava/lang/Object;

    move-result-object v2

    check-cast v2, Lcom/yandex/navikit/ui/guidance/context/LaneItem;

    # highlighted direction: '!' + id
    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/context/LaneItem;->getHighlightedLaneImage()Lcom/yandex/navikit/resources/ResourceId;

    move-result-object v3

    if-eqz v3, :ui_secondary

    invoke-virtual {v3}, Lcom/yandex/navikit/resources/ResourceId;->getInternalId()Ljava/lang/String;

    move-result-object v4

    if-eqz v4, :ui_secondary

    const/16 v0, 0x21

    invoke-virtual {v10, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v10

    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v10, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v10

    :ui_secondary
    # secondary directions: '|' + id
    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/context/LaneItem;->getSecondaryLanesImages()Ljava/util/List;

    move-result-object v5

    if-eqz v5, :ui_kind

    invoke-interface {v5}, Ljava/util/List;->iterator()Ljava/util/Iterator;

    move-result-object v6

    :ui_sec_loop
    invoke-interface {v6}, Ljava/util/Iterator;->hasNext()Z

    move-result v0

    if-eqz v0, :ui_kind

    invoke-interface {v6}, Ljava/util/Iterator;->next()Ljava/lang/Object;

    move-result-object v3

    check-cast v3, Lcom/yandex/navikit/resources/ResourceId;

    invoke-virtual {v3}, Lcom/yandex/navikit/resources/ResourceId;->getInternalId()Ljava/lang/String;

    move-result-object v4

    if-eqz v4, :ui_sec_loop

    const/16 v0, 0x7c

    invoke-virtual {v10, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v10

    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v10, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v10

    goto :ui_sec_loop

    :ui_kind
    # lane class id, aligned with the cell
    invoke-virtual {v2}, Lcom/yandex/navikit/ui/guidance/context/LaneItem;->getLaneKindImage()Lcom/yandex/navikit/resources/ResourceId;

    move-result-object v3

    if-eqz v3, :ui_cell_done

    invoke-virtual {v3}, Lcom/yandex/navikit/resources/ResourceId;->getInternalId()Ljava/lang/String;

    move-result-object v4

    if-eqz v4, :ui_cell_done

    invoke-static {v4}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->nz(Ljava/lang/String;)Ljava/lang/String;

    move-result-object v4

    invoke-virtual {v11, v4}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v11

    :ui_cell_done
    const/16 v0, 0x3b

    invoke-virtual {v10, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v10

    invoke-virtual {v11, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v11

    goto :ui_loop

    :ui_built
    invoke-virtual {v10}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v10

    invoke-virtual {v11}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v11

    # fields: flag, action, distance, description, lanes, kinds,
    #         camera, etaDistance, etaTime, arrival, progress,
    #         trafficSeconds, trafficSignal, timestamp
    new-instance v12, Ljava/lang/StringBuilder;

    invoke-direct {v12}, Ljava/lang/StringBuilder;-><init>()V

    const-string v0, "1"

    invoke-virtual {v12, v0}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v12

    const/16 v0, 0x1

    invoke-virtual {v12, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12, v10}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12, v0}, Ljava/lang/StringBuilder;->append(C)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12, v11}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v12

    # empty camera..traffic fields, then timestamp
    const-string v2, "\u0001\u0001\u0001\u0001\u0001null\u0001null\u0001\u0001"

    invoke-virtual {v12, v2}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-static {}, Ljava/lang/System;->currentTimeMillis()J

    move-result-wide v2

    invoke-static {v2, v3}, Ljava/lang/Long;->valueOf(J)Ljava/lang/Long;

    move-result-object v2

    invoke-static {v2}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ns(Ljava/lang/Object;)Ljava/lang/String;

    move-result-object v2

    invoke-virtual {v12, v2}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v12

    invoke-virtual {v12}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v2

    new-instance v3, Landroid/content/Intent;

    sget-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->ACTION_PANEL:Ljava/lang/String;

    invoke-direct {v3, v0}, Landroid/content/Intent;-><init>(Ljava/lang/String;)V

    const-string v0, "d"

    invoke-virtual {v3, v0, v2}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;

    sget-object v2, Lru/yandex/yandexnavi/hudbridge/HudBridge;->MOD_VERSION:Ljava/lang/String;

    const-string v0, "v"

    invoke-virtual {v3, v0, v2}, Landroid/content/Intent;->putExtra(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;

    invoke-static {v3}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->send(Landroid/content/Intent;)V

    :ui_empty
    :try_end_ui
    .catch Ljava/lang/Throwable; {:try_start_ui .. :try_end_ui} :catch_ui

    return-void

    :catch_ui
    move-exception v0

    const-string v0, "onUiLanes failed"

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    return-void
.end method

# ---------------------------------------------------------------------------
# Internals
# ---------------------------------------------------------------------------
.method private static getContext()Landroid/content/Context;
    .locals 1

    :try_start_0
    invoke-static {}, Landroid/app/ActivityThread;->currentApplication()Landroid/app/Application;

    move-result-object v0
    :try_end_0
    .catch Ljava/lang/Throwable; {:try_start_0 .. :try_end_0} :catch_0

    return-object v0

    :catch_0
    move-exception v0

    const-string v0, "getContext failed"

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    const/4 v0, 0x0

    return-object v0
.end method

.method private static send(Landroid/content/Intent;)V
    .locals 2

    :try_start_0
    sget-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->TARGET_PACKAGE:Ljava/lang/String;

    invoke-virtual {p0, v0}, Landroid/content/Intent;->setPackage(Ljava/lang/String;)Landroid/content/Intent;

    invoke-static {}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->getContext()Landroid/content/Context;

    move-result-object v0

    if-eqz v0, :send_no_ctx

    invoke-virtual {v0, p0}, Landroid/content/Context;->sendBroadcast(Landroid/content/Intent;)V

    const-string v0, "send ok"

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    goto :send_done

    :send_no_ctx
    const-string v0, "send: no context"

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    :send_done
    :try_end_0
    .catch Ljava/lang/Throwable; {:try_start_0 .. :try_end_0} :catch_0

    return-void

    :catch_0
    move-exception v0

    invoke-virtual {v0}, Ljava/lang/Throwable;->toString()Ljava/lang/String;

    move-result-object v0

    new-instance v1, Ljava/lang/StringBuilder;

    invoke-direct {v1}, Ljava/lang/StringBuilder;-><init>()V

    const-string v2, "send failed: "

    invoke-virtual {v1, v2}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v1

    invoke-virtual {v1, v0}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v1

    invoke-virtual {v1}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v0

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V

    return-void
.end method

.method private static logList(Ljava/util/List;)V
    .locals 2

    :try_start_ll
    new-instance v0, Ljava/lang/StringBuilder;

    invoke-direct {v0}, Ljava/lang/StringBuilder;-><init>()V

    const-string v1, "ui lanes: "

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    if-eqz p0, :ll_null

    invoke-interface {p0}, Ljava/util/List;->size()I

    move-result v1

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(I)Ljava/lang/StringBuilder;

    move-result-object v0

    goto :ll_done

    :ll_null
    const-string v1, "null"

    invoke-virtual {v0, v1}, Ljava/lang/StringBuilder;->append(Ljava/lang/String;)Ljava/lang/StringBuilder;

    move-result-object v0

    :ll_done
    invoke-virtual {v0}, Ljava/lang/StringBuilder;->toString()Ljava/lang/String;

    move-result-object v0

    invoke-static {v0}, Lru/yandex/yandexnavi/hudbridge/HudBridge;->log(Ljava/lang/String;)V
    :try_end_ll
    .catch Ljava/lang/Throwable; {:try_start_ll .. :try_end_ll} :catch_ll

    return-void

    :catch_ll
    move-exception v0

    return-void
.end method

.method private static log(Ljava/lang/String;)V
    .locals 2

    :try_start_0
    sget-object v0, Lru/yandex/yandexnavi/hudbridge/HudBridge;->TAG:Ljava/lang/String;

    invoke-static {v0, p0}, Landroid/util/Log;->d(Ljava/lang/String;Ljava/lang/String;)I
    :try_end_0
    .catch Ljava/lang/Throwable; {:try_start_0 .. :try_end_0} :catch_0

    return-void

    :catch_0
    move-exception v0

    return-void
.end method

.method private static nz(Ljava/lang/String;)Ljava/lang/String;
    .locals 1

    if-eqz p0, :nz_null

    return-object p0

    :nz_null
    const-string v0, ""

    return-object v0
.end method

.method private static ns(Ljava/lang/Object;)Ljava/lang/String;
    .locals 1

    invoke-static {p0}, Ljava/lang/String;->valueOf(Ljava/lang/Object;)Ljava/lang/String;

    move-result-object v0

    return-object v0
.end method
