import QtQuick
import QtQuick.Layouts
import org.kde.plasma.plasmoid
import org.kde.plasma.core as PlasmaCore
import org.kde.plasma.components as PC
import org.kde.plasma.plasma5support as Plasma5Support
import org.kde.kirigami as Kirigami

PlasmoidItem {
    id: root

    property var snapshot: ({
        configured: true,
        error: "",
        compact_text: "Ar · Carregando",
        icon_color: "#94a3b8",
        active_count: 0,
        climates: [],
        total_watts: 0,
        total_watts_text: "—",
        tooltip: "Conectando ao Home Assistant…",
        updated_at: ""
    })
    property string activeEntityId: ""
    property string activeCommand: ""
    property bool configuring: false
    property string statusMessage: ""
    property double pendingTemp: -1
    property string pendingTempEntity: ""
    property bool suppressCombo: false
    property bool allAirflow: false
    property bool draggingRoom: false

    readonly property bool vertical: Plasmoid.formFactor === PlasmaCore.Types.Vertical
    readonly property bool inPanel: [
        PlasmaCore.Types.TopEdge, PlasmaCore.Types.BottomEdge,
        PlasmaCore.Types.LeftEdge, PlasmaCore.Types.RightEdge
    ].indexOf(Plasmoid.location) !== -1

    readonly property var climates: snapshot.climates || []
    readonly property var activeClimate: {
        for (var i = 0; i < climates.length; i++) {
            if (climates[i].entity_id === activeEntityId) return climates[i];
        }
        return climates.length > 0 ? climates[0] : null;
    }
    readonly property var airflowRooms: allAirflow ? climates : (activeClimate ? [activeClimate] : [])
    readonly property var swingTargets: airflowRooms.filter(room => room.is_on && room.swing_modes.length > 0)
    readonly property var swingOptions: [
        { value: "off", label: "Parada" },
        { value: "vertical", label: "Vertical" },
        { value: "horizontal", label: "Horizontal" },
        { value: "both", label: "Ambas" }
    ]
    readonly property var verticalPositions: [
        { value: "up", label: "1 · Topo" },
        { value: "up_mid", label: "2 · Alto" },
        { value: "middle", label: "3 · Centro" },
        { value: "down_mid", label: "4 · Baixo" },
        { value: "down", label: "5 · Base" }
    ]

    readonly property string scriptPath: decodeURIComponent(
        Qt.resolvedUrl("../code/midea.py").toString().replace(/^file:\/\//, ""))
    readonly property string backendBase: "/usr/bin/python3 -B " + quote(scriptPath)
    readonly property string configCommand: backendBase + " --configure"

    Plasmoid.icon: "weather-snow"
    preferredRepresentation: inPanel ? compactRepresentation : fullRepresentation
    toolTipMainText: "Monitor Ar Midea"
    toolTipSubText: snapshot.tooltip || "Conectando ao Home Assistant…"
    toolTipTextFormat: Text.PlainText

    function quote(value) {
        return "'" + String(value).replace(/'/g, "'\\''") + "'";
    }

    function runCommand(cmd, feedback) {
        if (configuring) return;
        if (activeCommand) {
            executable.disconnectSource(activeCommand);
        }
        if (feedback !== undefined) statusMessage = feedback;
        activeCommand = cmd;
        executable.connectSource(cmd);
    }

    function refresh() {
        if (activeCommand || configuring || draggingRoom) return;
        runCommand(backendBase + " --read");
    }

    function callService(service, payload, feedback) {
        var cmd = backendBase + " --service " + quote(service) + " " + quote(JSON.stringify(payload));
        runCommand(cmd, feedback || "Enviando comando…");
    }

    function turnOffAll() {
        runCommand(backendBase + " --turn-off-all", "Desligando todos os aparelhos…");
    }

    function moveRoom(entityId, destination) {
        if (configuring || !climates || climates.length < 2) return;
        var source = -1;
        for (var i = 0; i < climates.length; i++) {
            if (climates[i].entity_id === entityId) {
                source = i;
                break;
            }
        }
        if (source < 0 || destination < 0 || destination >= climates.length || source === destination) return;

        var reordered = climates.slice();
        var moved = reordered.splice(source, 1)[0];
        reordered.splice(destination, 0, moved);
        var ids = reordered.map(function(c) { return c.entity_id; });

        var nextSnapshot = Object.assign({}, root.snapshot, { climates: reordered });
        root.snapshot = nextSnapshot;
        runCommand(backendBase + " --set-order " + quote(JSON.stringify(ids)), "Salvando ordem dos ambientes…");
    }

    function angleTargets(axis) {
        return airflowRooms.filter(room => room.is_on && room.airflow[axis]?.available)
            .map(room => room.airflow[axis]);
    }

    function angleOptions(axis) {
        const selectors = angleTargets(axis);
        if (selectors.length === 0) return activeClimate?.airflow[axis]?.options ?? [];
        return selectors[0].options.filter(option =>
            selectors.every(selector => selector.options.some(item => item.value === option.value)));
    }

    function adjustAirflow(option, axis) {
        if (!activeClimate || configuring || activeCommand) return;
        const target = quote(allAirflow ? "all" : activeClimate.entity_id);
        const command = axis
            ? " --set-airflow " + target + " " + quote(axis)
            : " --set-swing " + target;
        runCommand(backendBase + command + " " + quote(option.value),
            "Ajustando aletas: " + option.label + "…");
    }

    function positionSelected(axis, position) {
        const selectors = angleTargets(axis);
        return selectors.length > 0 && selectors.every(selector => selector.position === position);
    }

    function scheduleTemp(entityId, targetVal) {
        var clamped = Math.round(targetVal);
        pendingTempEntity = entityId;
        pendingTemp = clamped;
        statusMessage = "Ajustando temperatura para " + clamped + " °C…";
        tempDebounce.restart();
    }

    onExpandedChanged: {
        if (root.expanded) refresh();
    }

    Timer {
        id: tempDebounce
        interval: 350
        repeat: false
        onTriggered: {
            if (root.pendingTemp >= 0 && root.pendingTempEntity !== "") {
                var val = root.pendingTemp;
                var eid = root.pendingTempEntity;
                root.pendingTemp = -1;
                root.callService("set_temperature", { entity_id: eid, temperature: val },
                    "Ajustando temperatura para " + val + " °C…");
            }
        }
    }

    Plasma5Support.DataSource {
        id: executable
        engine: "executable"
        connectedSources: []
        onNewData: function(source, data) {
            disconnectSource(source);
            if (source === root.configCommand) {
                root.configuring = false;
                if (data["exit code"] === 0) {
                    root.activeCommand = "";
                    root.refresh();
                } else {
                    poll.restart();
                }
                return;
            }
            if (source !== root.activeCommand) return;
            root.activeCommand = "";
            try {
                if (data["exit code"] !== 0) throw new Error("backend");
                var parsed = JSON.parse(data.stdout);
                root.suppressCombo = true;
                root.snapshot = parsed;
                if (parsed.climates && parsed.climates.length > 0) {
                    var found = false;
                    for (var i = 0; i < parsed.climates.length; i++) {
                        if (parsed.climates[i].entity_id === root.activeEntityId) {
                            found = true;
                            break;
                        }
                    }
                    if (!found) {
                        const running = parsed.climates.find(room => room.is_on);
                        root.activeEntityId = (running || parsed.climates[0]).entity_id;
                    }
                }
                root.statusMessage = parsed.error || parsed.message || "";
                root.suppressCombo = false;
            } catch (err) {
                root.statusMessage = "Falha ao consultar o monitor. Verifique o Python 3.";
            }
            poll.restart();
        }
    }

    Timer {
        id: poll
        interval: 10000
        repeat: true
        running: true
        onTriggered: root.refresh()
    }

    Component.onCompleted: refresh()

    compactRepresentation: Item {
        Layout.minimumWidth: root.vertical ? 0 : compactRow.implicitWidth + 14
        Layout.preferredWidth: root.vertical ? 44 : compactRow.implicitWidth + 14
        Layout.minimumHeight: root.vertical ? compactRow.implicitHeight + 10 : 0

        activeFocusOnTab: true
        Accessible.role: Accessible.Button
        Accessible.name: root.toolTipMainText
        Accessible.description: root.toolTipSubText

        RowLayout {
            id: compactRow
            anchors.centerIn: parent
            spacing: 6

            Canvas {
                id: snowCanvas
                Layout.preferredWidth: 18
                Layout.preferredHeight: 18
                property string strokeColor: root.snapshot.icon_color || "#94a3b8"
                onStrokeColorChanged: requestPaint()
                onPaint: {
                    var ctx = getContext("2d");
                    ctx.clearRect(0, 0, width, height);
                    ctx.strokeStyle = strokeColor;
                    ctx.lineWidth = 1.6;
                    ctx.lineCap = "round";
                    var cx = width / 2;
                    var cy = height / 2;
                    var r = Math.min(width, height) * 0.42;
                    for (var i = 0; i < 6; i++) {
                        var a = i * Math.PI / 3;
                        ctx.beginPath();
                        ctx.moveTo(cx, cy);
                        ctx.lineTo(cx + Math.cos(a) * r, cy + Math.sin(a) * r);
                        var bx = cx + Math.cos(a) * r * 0.62;
                        var by = cy + Math.sin(a) * r * 0.62;
                        var br = r * 0.30;
                        ctx.moveTo(bx, by);
                        ctx.lineTo(bx + Math.cos(a + 0.7) * br, by + Math.sin(a + 0.7) * br);
                        ctx.moveTo(bx, by);
                        ctx.lineTo(bx + Math.cos(a - 0.7) * br, by + Math.sin(a - 0.7) * br);
                        ctx.stroke();
                    }
                }
            }

            PC.Label {
                visible: !root.vertical
                text: root.snapshot.compact_text || "Ar"
                color: (root.snapshot.active_count || 0) > 0 ? "#7dd3fc" : Kirigami.Theme.textColor
                font.weight: (root.snapshot.active_count || 0) > 0 ? Font.DemiBold : Font.Normal
                textFormat: Text.PlainText
            }
        }

        MouseArea {
            anchors.fill: parent
            cursorShape: Qt.PointingHandCursor
            onClicked: root.expanded = !root.expanded
        }
    }

    fullRepresentation: Item {
        Layout.minimumWidth: 440
        Layout.preferredWidth: 460
        Layout.minimumHeight: 340
        Layout.preferredHeight: Math.min(mainCol.implicitHeight + footer.implicitHeight + 34, 730)

        ColumnLayout {
            anchors.fill: parent
            anchors.margins: 12
            spacing: 10

            PC.ScrollView {
                id: controlsScroll
                Layout.fillWidth: true
                Layout.fillHeight: true
                Layout.minimumHeight: 0
                Layout.preferredHeight: 0
                contentWidth: availableWidth
                contentHeight: mainCol.implicitHeight
                PC.ScrollBar.horizontal.policy: PC.ScrollBar.AlwaysOff
                PC.ScrollBar.vertical.policy: PC.ScrollBar.AsNeeded

                ColumnLayout {
                    id: mainCol
                    width: controlsScroll.contentWidth
                    spacing: 10

                    // Room selector strip
                    Rectangle {
                        id: roomStrip
                        Layout.fillWidth: true
                        Layout.preferredHeight: 54
                        radius: 10
                        color: Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.08)
                        visible: root.climates.length > 0

                        property bool dragActive: false
                        property int dragSourceIndex: -1
                        property string dragSourceId: ""
                        property int dragTargetIndex: -1
                        property real dragPointerX: 0
                        property real dragOffsetX: 0
                        property real dragWidth: 0
                        property var dragModelData: null

                        function resetDrag() {
                            dragActive = false;
                            dragSourceIndex = -1;
                            dragSourceId = "";
                            dragTargetIndex = -1;
                            dragPointerX = 0;
                            dragOffsetX = 0;
                            dragWidth = 0;
                            dragModelData = null;
                            root.draggingRoom = false;
                        }

                        function targetIndexForX(xInStrip) {
                            var count = roomRepeater.count;
                            if (count <= 0) return -1;
                            if (xInStrip < roomRow.x) return 0;
                            for (var i = 0; i < count; i++) {
                                var item = roomRepeater.itemAt(i);
                                if (!item) continue;
                                var left = roomRow.x + item.x;
                                var right = left + item.width;
                                if (xInStrip <= right) return i;
                            }
                            return count - 1;
                        }

                        Connections {
                            target: root
                            function onExpandedChanged() {
                                if (!root.expanded) {
                                    roomStrip.resetDrag();
                                    tabContextMenu.close();
                                }
                            }
                        }

                        RowLayout {
                            id: roomRow
                            anchors.fill: parent
                            anchors.margins: 4
                            spacing: 5

                            Repeater {
                                id: roomRepeater
                                model: root.climates
                                delegate: Rectangle {
                                    id: tabItem
                                    required property var modelData
                                    required property int index
                                    readonly property bool selected: root.activeClimate && modelData.entity_id === root.activeClimate.entity_id
                                    readonly property bool isDragged: roomStrip.dragActive && roomStrip.dragSourceIndex === index
                                    readonly property bool isDropTarget: roomStrip.dragActive && roomStrip.dragTargetIndex === index && roomStrip.dragSourceIndex !== index
                                    Layout.fillWidth: true
                                    Layout.fillHeight: true
                                    radius: 8
                                    opacity: isDragged ? 0.35 : 1.0
                                    color: isDropTarget
                                        ? Qt.rgba(Kirigami.Theme.highlightColor.r, Kirigami.Theme.highlightColor.g, Kirigami.Theme.highlightColor.b, 0.22)
                                        : (selected
                                            ? Kirigami.Theme.backgroundColor
                                            : (tabHover.containsMouse ? Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.07) : "transparent"))
                                    border.width: isDropTarget ? 2 : (selected ? 1.5 : 0)
                                    border.color: isDropTarget ? Kirigami.Theme.highlightColor : (selected ? modelData.mode_color : "transparent")
                                    Accessible.role: Accessible.PageTab
                                    Accessible.name: modelData.short_name

                                    RowLayout {
                                        anchors.fill: parent
                                        anchors.leftMargin: 8
                                        anchors.rightMargin: 6
                                        spacing: 6

                                        Rectangle {
                                            width: 9
                                            height: 9
                                            radius: 4.5
                                            color: tabItem.modelData.mode_color
                                            Layout.alignment: Qt.AlignVCenter
                                        }

                                        ColumnLayout {
                                            Layout.fillWidth: true
                                            spacing: 0

                                            PC.Label {
                                                Layout.fillWidth: true
                                                text: tabItem.modelData.short_name
                                                font.bold: true
                                                font.pixelSize: 12
                                                elide: Text.ElideRight
                                                textFormat: Text.PlainText
                                            }

                                            PC.Label {
                                                Layout.fillWidth: true
                                                text: (tabItem.modelData.is_on ? (Math.round(tabItem.modelData.target_temp) + "°") : "Off") + " · " + tabItem.modelData.power_text
                                                font.pixelSize: 10
                                                opacity: 0.72
                                                elide: Text.ElideRight
                                                textFormat: Text.PlainText
                                            }
                                        }
                                    }

                                    PC.ToolTip {
                                        y: tabItem.height + 4
                                        visible: tabHover.containsMouse && root.climates.length > 1 && !roomStrip.dragActive && !tabContextMenu.opened
                                        text: "Arraste para mudar a ordem ou clique com o botão direito."
                                    }

                                    MouseArea {
                                        id: tabHover
                                        anchors.fill: parent
                                        hoverEnabled: true
                                        acceptedButtons: Qt.LeftButton | Qt.RightButton
                                        preventStealing: true
                                        cursorShape: roomStrip.dragActive ? Qt.ClosedHandCursor : Qt.PointingHandCursor

                                        property bool leftPressed: false
                                        property real pressStripX: 0
                                        property real pressStripY: 0
                                        property real pressLocalX: 0

                                        onPressed: function(mouse) {
                                            if (mouse.button === Qt.RightButton) {
                                                leftPressed = false;
                                                roomStrip.resetDrag();
                                                if (root.climates.length > 1) {
                                                    tabContextMenu.roomId = tabItem.modelData.entity_id;
                                                    tabContextMenu.roomIndex = tabItem.index;
                                                    tabContextMenu.popup(tabItem, mouse.x, mouse.y);
                                                }
                                                return;
                                            }
                                            if (mouse.button === Qt.LeftButton) {
                                                var pt = tabItem.mapToItem(roomStrip, mouse.x, mouse.y);
                                                pressStripX = pt.x;
                                                pressStripY = pt.y;
                                                pressLocalX = mouse.x;
                                                leftPressed = true;
                                            }
                                        }

                                        onPositionChanged: function(mouse) {
                                            if (!leftPressed || !(mouse.buttons & Qt.LeftButton) || root.climates.length < 2) return;
                                            var pt = tabItem.mapToItem(roomStrip, mouse.x, mouse.y);
                                            if (!roomStrip.dragActive) {
                                                var dx = pt.x - pressStripX;
                                                var dy = pt.y - pressStripY;
                                                if (Math.hypot(dx, dy) < 8) return;
                                                roomStrip.dragActive = true;
                                                root.draggingRoom = true;
                                                roomStrip.dragSourceIndex = tabItem.index;
                                                roomStrip.dragSourceId = tabItem.modelData.entity_id;
                                                roomStrip.dragOffsetX = pressLocalX;
                                                roomStrip.dragWidth = tabItem.width;
                                                roomStrip.dragModelData = tabItem.modelData;
                                            }
                                            roomStrip.dragPointerX = pt.x;
                                            roomStrip.dragTargetIndex = roomStrip.targetIndexForX(pt.x);
                                        }

                                        onReleased: function(mouse) {
                                            if (mouse.button !== Qt.LeftButton) return;
                                            var wasLeftPressed = leftPressed;
                                            leftPressed = false;
                                            if (roomStrip.dragActive) {
                                                var srcId = roomStrip.dragSourceId;
                                                var srcIdx = roomStrip.dragSourceIndex;
                                                var dstIdx = roomStrip.dragTargetIndex;
                                                roomStrip.resetDrag();
                                                if (dstIdx >= 0 && dstIdx !== srcIdx) {
                                                    Qt.callLater(function() { root.moveRoom(srcId, dstIdx); });
                                                }
                                                return;
                                            }
                                            if (wasLeftPressed && mouse.x >= 0 && mouse.x <= tabItem.width && mouse.y >= 0 && mouse.y <= tabItem.height) {
                                                root.activeEntityId = tabItem.modelData.entity_id;
                                            }
                                        }

                                        onCanceled: {
                                            leftPressed = false;
                                            roomStrip.resetDrag();
                                        }
                                    }
                                }
                            }
                        }

                        Rectangle {
                            id: dragGhost
                            visible: roomStrip.dragActive && roomStrip.dragModelData !== null
                            z: 10
                            y: 4
                            height: Math.max(0, roomStrip.height - 8)
                            width: roomStrip.dragWidth
                            x: Math.max(4, Math.min(roomStrip.dragPointerX - roomStrip.dragOffsetX, roomStrip.width - width - 4))
                            radius: 8
                            color: Kirigami.Theme.backgroundColor
                            border.width: 1.5
                            border.color: roomStrip.dragModelData ? roomStrip.dragModelData.mode_color : Kirigami.Theme.highlightColor
                            opacity: 0.92

                            RowLayout {
                                anchors.fill: parent
                                anchors.leftMargin: 8
                                anchors.rightMargin: 6
                                spacing: 6

                                Rectangle {
                                    width: 9
                                    height: 9
                                    radius: 4.5
                                    color: roomStrip.dragModelData ? roomStrip.dragModelData.mode_color : "#94a3b8"
                                    Layout.alignment: Qt.AlignVCenter
                                }

                                ColumnLayout {
                                    Layout.fillWidth: true
                                    spacing: 0

                                    PC.Label {
                                        Layout.fillWidth: true
                                        text: roomStrip.dragModelData ? roomStrip.dragModelData.short_name : ""
                                        font.bold: true
                                        font.pixelSize: 12
                                        elide: Text.ElideRight
                                        textFormat: Text.PlainText
                                    }

                                    PC.Label {
                                        Layout.fillWidth: true
                                        text: roomStrip.dragModelData
                                            ? ((roomStrip.dragModelData.is_on ? (Math.round(roomStrip.dragModelData.target_temp) + "°") : "Off") + " · " + roomStrip.dragModelData.power_text)
                                            : ""
                                        font.pixelSize: 10
                                        opacity: 0.72
                                        elide: Text.ElideRight
                                        textFormat: Text.PlainText
                                    }
                                }
                            }
                        }

                        PC.Menu {
                            id: tabContextMenu
                            property string roomId: ""
                            property int roomIndex: -1

                            PC.MenuItem {
                                text: "Mover para o início"
                                enabled: tabContextMenu.roomIndex > 0 && !root.configuring
                                onTriggered: root.moveRoom(tabContextMenu.roomId, 0)
                            }
                            PC.MenuItem {
                                text: "Mover para a esquerda"
                                enabled: tabContextMenu.roomIndex > 0 && !root.configuring
                                onTriggered: root.moveRoom(tabContextMenu.roomId, tabContextMenu.roomIndex - 1)
                            }
                            PC.MenuItem {
                                text: "Mover para a direita"
                                enabled: tabContextMenu.roomIndex >= 0 && tabContextMenu.roomIndex < root.climates.length - 1 && !root.configuring
                                onTriggered: root.moveRoom(tabContextMenu.roomId, tabContextMenu.roomIndex + 1)
                            }
                        }
                    }

                    // Active Room Header + Power Button
                    RowLayout {
                        Layout.fillWidth: true
                        spacing: 8

                        ColumnLayout {
                            Layout.fillWidth: true
                            spacing: 2

                            PC.Label {
                                Layout.fillWidth: true
                                text: root.activeClimate ? root.activeClimate.friendly_name.toUpperCase() : "MONITOR AR MIDEA"
                                font.bold: true
                                font.pixelSize: 15
                                elide: Text.ElideRight
                                textFormat: Text.PlainText
                            }

                            PC.Label {
                                Layout.fillWidth: true
                                text: root.activeClimate
                                    ? ("Ambiente: " + root.activeClimate.current_temp_text + "  ·  Estado: " + root.activeClimate.state_label)
                                    : (root.snapshot.error || "Aguardando Home Assistant…")
                                font.pixelSize: 12
                                opacity: 0.78
                                textFormat: Text.PlainText
                            }

                            PC.Label {
                                Layout.fillWidth: true
                                visible: root.activeClimate !== null
                                text: {
                                    if (!root.activeClimate) return "";
                                    var s = "Consumo: " + root.activeClimate.power_text;
                                    if (root.activeClimate.current_energy_text) s += "  ·  Sessão: " + root.activeClimate.current_energy_text;
                                    if (root.activeClimate.total_energy_text) s += "  ·  Total: " + root.activeClimate.total_energy_text;
                                    return s;
                                }
                                font.pixelSize: 11
                                font.bold: true
                                color: "#0ea5e9"
                                elide: Text.ElideRight
                                textFormat: Text.PlainText
                            }
                        }

                        Rectangle {
                            visible: root.activeClimate !== null
                            Layout.preferredWidth: 104
                            Layout.preferredHeight: 36
                            radius: 9
                            color: root.activeClimate && root.activeClimate.is_on ? "#ef4444" : "#10b981"
                            opacity: powerHover.containsMouse ? 0.9 : 1.0

                            PC.Label {
                                anchors.centerIn: parent
                                text: root.activeClimate && root.activeClimate.is_on ? "Desligar" : "Ligar"
                                color: "#ffffff"
                                font.bold: true
                                font.pixelSize: 13
                            }

                            MouseArea {
                                id: powerHover
                                anchors.fill: parent
                                hoverEnabled: true
                                cursorShape: Qt.PointingHandCursor
                                onClicked: {
                                    if (!root.activeClimate) return;
                                    var nextMode = root.activeClimate.is_on ? "off" : "cool";
                                    root.callService("set_hvac_mode", {
                                        entity_id: root.activeClimate.entity_id,
                                        hvac_mode: nextMode
                                    }, nextMode === "off" ? "Desligando…" : "Ligando em modo Resfriar…");
                                }
                            }
                        }
                    }

                    // Temperature Card
                    Rectangle {
                        visible: root.activeClimate !== null
                        Layout.fillWidth: true
                        Layout.preferredHeight: 112
                        radius: 10
                        color: Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.05)
                        border.width: 1
                        border.color: Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.14)

                        ColumnLayout {
                            anchors.fill: parent
                            anchors.margins: 10
                            spacing: 4

                            RowLayout {
                                Layout.fillWidth: true

                                PC.Button {
                                    Layout.preferredWidth: 46
                                    Layout.preferredHeight: 38
                                    text: "−"
                                    font.bold: true
                                    font.pixelSize: 18
                                    onClicked: {
                                        if (!root.activeClimate) return;
                                        var cur = (root.pendingTemp >= 0 && root.pendingTempEntity === root.activeClimate.entity_id)
                                            ? root.pendingTemp : root.activeClimate.target_temp;
                                        var nxt = Math.max(root.activeClimate.min_temp, cur - 1);
                                        root.scheduleTemp(root.activeClimate.entity_id, nxt);
                                    }
                                }

                                PC.Label {
                                    Layout.fillWidth: true
                                    horizontalAlignment: Text.AlignHCenter
                                    text: {
                                        if (!root.activeClimate) return "—";
                                        var val = (root.pendingTemp >= 0 && root.pendingTempEntity === root.activeClimate.entity_id)
                                            ? root.pendingTemp : root.activeClimate.target_temp;
                                        return Math.round(val) + " °C";
                                    }
                                    font.bold: true
                                    font.pixelSize: 28
                                    textFormat: Text.PlainText
                                }

                                PC.Button {
                                    Layout.preferredWidth: 46
                                    Layout.preferredHeight: 38
                                    text: "+"
                                    font.bold: true
                                    font.pixelSize: 18
                                    onClicked: {
                                        if (!root.activeClimate) return;
                                        var cur = (root.pendingTemp >= 0 && root.pendingTempEntity === root.activeClimate.entity_id)
                                            ? root.pendingTemp : root.activeClimate.target_temp;
                                        var nxt = Math.min(root.activeClimate.max_temp, cur + 1);
                                        root.scheduleTemp(root.activeClimate.entity_id, nxt);
                                    }
                                }
                            }

                            PC.Slider {
                                id: tempSlider
                                Layout.fillWidth: true
                                from: root.activeClimate ? root.activeClimate.min_temp : 16
                                to: root.activeClimate ? root.activeClimate.max_temp : 30
                                stepSize: 1
                                snapMode: PC.Slider.SnapAlways
                                value: {
                                    if (!root.activeClimate) return 24;
                                    if (root.pendingTemp >= 0 && root.pendingTempEntity === root.activeClimate.entity_id)
                                        return root.pendingTemp;
                                    return root.activeClimate.target_temp;
                                }
                                onMoved: {
                                    if (!root.activeClimate) return;
                                    root.scheduleTemp(root.activeClimate.entity_id, value);
                                }
                            }

                            RowLayout {
                                Layout.fillWidth: true
                                PC.Label {
                                    text: root.activeClimate ? (Math.round(root.activeClimate.min_temp) + " °C") : "16 °C"
                                    font.pixelSize: 10
                                    opacity: 0.65
                                }
                                Item { Layout.fillWidth: true }
                                PC.Label {
                                    text: root.activeClimate ? (Math.round(root.activeClimate.max_temp) + " °C") : "30 °C"
                                    font.pixelSize: 10
                                    opacity: 0.65
                                }
                            }
                        }
                    }

                    // HVAC Mode section
                    ColumnLayout {
                        visible: root.activeClimate !== null
                        Layout.fillWidth: true
                        spacing: 4

                        PC.Label {
                            text: "Modo de operação"
                            font.bold: true
                            font.pixelSize: 12
                        }

                        RowLayout {
                            Layout.fillWidth: true
                            spacing: 4

                            Repeater {
                                model: root.activeClimate ? root.activeClimate.hvac_modes : []
                                delegate: Rectangle {
                                    required property var modelData
                                    readonly property bool selected: root.activeClimate && root.activeClimate.state === modelData.value
                                    Layout.fillWidth: true
                                    Layout.preferredHeight: 30
                                    radius: 8
                                    color: selected ? modelData.color : (mHover.containsMouse ? Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.12) : Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.05))
                                    border.width: 1
                                    border.color: selected ? modelData.color : Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.18)

                                    PC.Label {
                                        anchors.centerIn: parent
                                        text: modelData.label
                                        color: selected ? "#ffffff" : Kirigami.Theme.textColor
                                        font.bold: selected
                                        font.pixelSize: 11
                                        textFormat: Text.PlainText
                                    }

                                    MouseArea {
                                        id: mHover
                                        anchors.fill: parent
                                        hoverEnabled: true
                                        cursorShape: Qt.PointingHandCursor
                                        onClicked: {
                                            if (!root.activeClimate) return;
                                            root.callService("set_hvac_mode", {
                                                entity_id: root.activeClimate.entity_id,
                                                hvac_mode: modelData.value
                                            }, "Alterando modo para " + modelData.label + "…");
                                        }
                                    }
                                }
                            }
                        }
                    }

                    // Fan Mode section
                    ColumnLayout {
                        visible: root.activeClimate !== null
                        Layout.fillWidth: true
                        spacing: 4

                        PC.Label {
                            text: "Velocidade da ventilação"
                            font.bold: true
                            font.pixelSize: 12
                        }

                        RowLayout {
                            Layout.fillWidth: true
                            spacing: 4

                            Repeater {
                                model: root.activeClimate ? root.activeClimate.fan_modes : []
                                delegate: Rectangle {
                                    required property var modelData
                                    readonly property bool selected: root.activeClimate && root.activeClimate.fan_mode === modelData.value
                                    Layout.fillWidth: true
                                    Layout.preferredHeight: 30
                                    radius: 8
                                    color: selected ? "#3b82f6" : (fHover.containsMouse ? Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.12) : Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.05))
                                    border.width: 1
                                    border.color: selected ? "#3b82f6" : Qt.rgba(Kirigami.Theme.textColor.r, Kirigami.Theme.textColor.g, Kirigami.Theme.textColor.b, 0.18)

                                    PC.Label {
                                        anchors.centerIn: parent
                                        text: modelData.label
                                        color: selected ? "#ffffff" : Kirigami.Theme.textColor
                                        font.bold: selected
                                        font.pixelSize: 11
                                        textFormat: Text.PlainText
                                    }

                                    MouseArea {
                                        id: fHover
                                        anchors.fill: parent
                                        hoverEnabled: true
                                        cursorShape: Qt.PointingHandCursor
                                        onClicked: {
                                            if (!root.activeClimate) return;
                                            root.callService("set_fan_mode", {
                                                entity_id: root.activeClimate.entity_id,
                                                fan_mode: modelData.value
                                            }, "Alterando ventilação para " + modelData.label + "…");
                                        }
                                    }
                                }
                            }
                        }
                    }

                    ColumnLayout {
                        visible: root.activeClimate !== null
                        Layout.fillWidth: true
                        spacing: 4

                        RowLayout {
                            Layout.fillWidth: true

                            PC.Label {
                                Layout.fillWidth: true
                                text: "Direção da saída de ar"
                                font.bold: true
                                font.pixelSize: 12
                            }

                            PC.CheckBox {
                                text: "Todos os ligados"
                                checked: root.allAirflow
                                enabled: root.climates.length > 1
                                onToggled: root.allAirflow = checked
                            }
                        }

                        RowLayout {
                            Layout.fillWidth: true
                            spacing: 4

                            Repeater {
                                model: root.swingOptions
                                delegate: PC.Button {
                                    required property var modelData
                                    Layout.fillWidth: true
                                    text: modelData.label
                                    Accessible.name: "Oscilação: " + modelData.label
                                    enabled: !root.configuring && !root.activeCommand && root.swingTargets.length > 0
                                        && root.swingTargets.every(room => room.swing_modes.some(mode => mode.value === modelData.value))
                                    highlighted: root.swingTargets.length > 0
                                        && root.swingTargets.every(room => room.swing_mode === modelData.value)
                                    onClicked: root.adjustAirflow(modelData, "")
                                }
                            }
                        }

                        RowLayout {
                            Layout.fillWidth: true

                            PC.Label {
                                Layout.fillWidth: true
                                text: "Posição vertical da aleta"
                                font.bold: true
                            }

                            PC.Button {
                                text: "Sem ajuste"
                                visible: root.angleOptions("vertical").some(option => option.value === "off")
                                enabled: !root.configuring && !root.activeCommand && root.angleTargets("vertical").length > 0
                                highlighted: root.positionSelected("vertical", "off")
                                onClicked: root.adjustAirflow({ value: "off", label: text }, "vertical")
                            }
                        }

                        RowLayout {
                            Layout.fillWidth: true
                            spacing: 4

                            Repeater {
                                model: root.verticalPositions
                                delegate: PC.Button {
                                    required property var modelData
                                    Layout.fillWidth: true
                                    text: modelData.label
                                    Accessible.name: "Posição vertical " + text
                                    enabled: !root.configuring && !root.activeCommand
                                        && root.angleTargets("vertical").length > 0
                                        && root.angleOptions("vertical").some(option => option.value === modelData.value)
                                    highlighted: root.positionSelected("vertical", modelData.value)
                                    onClicked: root.adjustAirflow(modelData, "vertical")
                                }
                            }
                        }

                        PC.Label {
                            Layout.fillWidth: true
                            visible: root.angleTargets("vertical").length === 0
                            text: root.allAirflow ? "Nenhum aparelho ligado permite ajustar a posição vertical."
                                : !root.activeClimate?.is_on ? "Ligue este aparelho ou escolha um cômodo ligado para ajustar a aleta."
                                : "A posição vertical está indisponível neste aparelho."
                            font.pixelSize: 11
                            wrapMode: Text.Wrap
                        }

                        PC.ComboBox {
                            implicitWidth: 190
                            implicitHeight: 32
                            Layout.fillWidth: true
                            model: root.angleOptions("horizontal")
                            textRole: "label"
                            displayText: "Posição horizontal"
                            Accessible.name: displayText
                            enabled: !root.configuring && !root.activeCommand && root.angleTargets("horizontal").length > 0 && count > 0
                            onActivated: function(index) {
                                const option = model[index];
                                if (option) root.adjustAirflow(option, "horizontal");
                            }
                        }

                        Repeater {
                            model: root.airflowRooms
                            delegate: PC.Label {
                                required property var modelData
                                Layout.fillWidth: true
                                text: {
                                    const room = modelData;
                                    const prefix = root.allAirflow ? room.short_name + " · " : "";
                                    if (!room.is_on) return prefix + room.state_label;
                                    const vertical = room.airflow.vertical?.label ?? "—";
                                    const horizontal = room.airflow.horizontal?.label ?? "—";
                                    return prefix + "Oscilação: " + room.swing_label + " · Vertical: "
                                        + vertical + " · Horizontal: " + horizontal;
                                }
                                font.pixelSize: 11
                                opacity: 0.78
                                wrapMode: Text.Wrap
                                textFormat: Text.PlainText
                            }
                        }
                    }

                    RowLayout {
                        visible: root.activeClimate !== null
                        Layout.fillWidth: true
                        spacing: 10

                        PC.Label {
                            text: "Função especial"
                            font.bold: true
                            font.pixelSize: 11
                        }

                        PC.ComboBox {
                            id: presetCombo
                            implicitWidth: 190
                            implicitHeight: 32
                            Layout.fillWidth: true
                            model: root.activeClimate ? root.activeClimate.preset_modes : []
                            textRole: "label"
                            currentIndex: {
                                if (!root.activeClimate) return -1;
                                var list = root.activeClimate.preset_modes || [];
                                for (var i = 0; i < list.length; i++) {
                                    if (list[i].value === root.activeClimate.preset_mode) return i;
                                }
                                return 0;
                            }
                            onActivated: function(idx) {
                                if (root.suppressCombo || !root.activeClimate) return;
                                var item = root.activeClimate.preset_modes[idx];
                                if (item) {
                                    root.callService("set_preset_mode", {
                                        entity_id: root.activeClimate.entity_id,
                                        preset_mode: item.value
                                    }, "Alterando função para " + item.label + "…");
                                }
                            }
                        }
                    }
                }
            }

            ColumnLayout {
                id: footer
                Layout.fillWidth: true
                spacing: 6

                // Status bar
                PC.Label {
                    Layout.fillWidth: true
                    text: root.statusMessage || (root.climates.length > 0
                        ? ("Total " + root.climates.length + " aparelhos: " + root.snapshot.total_watts_text + "  ·  Atualizado às " + (root.snapshot.updated_at || "—"))
                        : (root.snapshot.error || "Conectando ao Home Assistant…"))
                    font.pixelSize: 11
                    opacity: 0.72
                    elide: Text.ElideRight
                    textFormat: Text.PlainText
                }

                // Bottom action buttons
                RowLayout {
                    Layout.fillWidth: true
                    spacing: 6

                    PC.Button {
                        text: "Desligar todos"
                        enabled: !root.configuring && root.climates.length > 0
                        onClicked: root.turnOffAll()
                    }

                    Item { Layout.fillWidth: true }

                    PC.Button {
                        text: "Atualizar"
                        enabled: !root.configuring
                        onClicked: root.refresh()
                    }

                    PC.Button {
                        text: "Configurar HA"
                        enabled: !root.configuring
                        onClicked: {
                            root.configuring = true;
                            executable.connectSource(root.configCommand);
                        }
                    }
                }
            }
        }
    }
}
