#!/usr/bin/env python3
import json
import math
import os
from pathlib import Path
import sys
import tempfile
import time
from datetime import datetime
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener

XDG_CONFIG = Path(os.environ.get("XDG_CONFIG_HOME") or Path.home() / ".config")
CONFIG = XDG_CONFIG / "monitor-ar-midea" / "settings.json"
SOLAR_CONFIG = XDG_CONFIG / "monitor-solar" / "settings.json"
DEFAULTS = {"url": "", "token": "", "room_order": []}

HVAC_ORDER = ("cool", "auto", "dry", "heat", "fan_only", "off")

MODE_COLORS = {
    "cool": "#0ea5e9",
    "heat": "#f97316",
    "dry": "#14b8a6",
    "fan_only": "#6366f1",
    "auto": "#10b981",
    "off": "#94a3b8",
}

MODE_LABELS = {
    "off": "Desligado",
    "cool": "Resfriar",
    "heat": "Aquecer",
    "dry": "Desumid.",
    "fan_only": "Ventilar",
    "auto": "Auto",
}

FAN_LABELS = {
    "auto": "Auto",
    "silent": "Silenc.",
    "low": "Baixa",
    "medium": "Média",
    "high": "Alta",
    "full": "Turbo",
}

SWING_LABELS = {
    "off": "Parada",
    "vertical": "Vertical",
    "horizontal": "Horizontal",
    "both": "Ambas",
}

AIRFLOW_LABELS = {
    "off": "Desativada",
    "up": "Para cima",
    "up_mid": "Entre cima e centro",
    "middle": "Centro",
    "down_mid": "Entre centro e baixo",
    "down": "Para baixo",
    "left": "Esquerda",
    "left_mid": "Entre esquerda e centro",
    "right_mid": "Entre centro e direita",
    "right": "Direita",
}
AIRFLOW_AXES = ("vertical", "horizontal")

PRESET_LABELS = {
    "none": "Normal",
    "eco": "Eco",
    "boost": "Turbo (Boost)",
    "sleep": "Dormir (Sleep)",
    "comfort": "Conforto",
    "away": "Ausente",
}


class MonitorError(Exception):
    pass


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def fmt_pt(value, decimals=0):
    if decimals == 0:
        s = f"{value:,.0f}"
    else:
        s = f"{value:,.{decimals}f}"
    return s.replace(",", "X").replace(".", ",").replace("X", ".")


def format_watts(watts):
    if watts is None:
        return "—"
    if watts >= 100:
        return f"{fmt_pt(watts, 0)} W"
    return f"{fmt_pt(watts, 1)} W"


def short_room_name(name):
    if not name or not name.strip():
        return "Ar"
    n = name.strip()
    if n.lower().startswith("ar-"):
        n = n[3:].strip()
    elif n.lower().startswith("ar "):
        n = n[3:].strip()
    if "sala" in n.lower():
        return "Sala"
    return n[:12] if len(n) > 12 else n


def mode_color(state):
    return MODE_COLORS.get((state or "").lower(), "#94a3b8")


def mode_label(mode):
    return MODE_LABELS.get((mode or "").lower(), mode or "—")


def fan_label(mode):
    return FAN_LABELS.get((mode or "").lower(), mode or "—")


def swing_label(mode):
    return SWING_LABELS.get((mode or "").lower(), mode or "—")


def preset_label(mode):
    return PRESET_LABELS.get((mode or "").lower(), mode or "—")


def normalize_room_order(raw):
    if not isinstance(raw, list):
        return []
    order = []
    seen = set()
    for item in raw:
        if not isinstance(item, str):
            continue
        eid = item.strip()
        if eid and eid not in seen:
            seen.add(eid)
            order.append(eid)
    return order


def load_settings():
    for path, import_to_own in ((CONFIG, False), (SOLAR_CONFIG, True)):
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            url = str(data.get("url") or "").strip().rstrip("/")
            token = str(data.get("token") or "").strip()
            if url and token:
                settings = {
                    "url": url,
                    "token": token,
                    "room_order": [] if import_to_own else normalize_room_order(data.get("room_order")),
                }
                if import_to_own:
                    try:
                        save_settings(settings)
                    except OSError:
                        pass
                return settings
        except (FileNotFoundError, ValueError, TypeError, OSError):
            continue
    return {"url": "", "token": "", "room_order": []}


def save_settings(settings):
    CONFIG.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=CONFIG.parent, delete=False) as output:
        temp = Path(output.name)
        try:
            os.chmod(temp, 0o600)
            payload = {
                "url": settings["url"],
                "token": settings["token"],
                "room_order": normalize_room_order(settings.get("room_order")),
            }
            json.dump(payload, output, ensure_ascii=False)
            output.close()
            temp.replace(CONFIG)
        finally:
            temp.unlink(missing_ok=True)


def validate_settings(settings):
    try:
        url = urlsplit(settings["url"])
        valid_url = url.scheme in ("http", "https") and bool(url.hostname) and not (
            url.username is not None or url.query or url.fragment
        )
        _ = url.port
    except ValueError:
        valid_url = False
    if not valid_url:
        raise MonitorError("Informe o endereço HTTP ou HTTPS do Home Assistant.")
    if not settings["token"] or any(c.isspace() for c in settings["token"]):
        raise MonitorError("Informe um token válido do Home Assistant.")


def ha_request(settings, path, method="GET", payload=None):
    validate_settings(settings)
    headers = {"Authorization": "Bearer " + settings["token"]}
    data = None
    if payload is not None:
        data = json.dumps(payload).encode("utf-8")
        headers["Content-Type"] = "application/json"
    req = Request(settings["url"].rstrip("/") + path, data=data, headers=headers, method=method)
    try:
        with build_opener(NoRedirect()).open(req, timeout=8) as resp:
            body = resp.read().decode("utf-8")
            return json.loads(body) if body.strip() else {}
    except HTTPError as err:
        if err.code in (401, 403):
            raise MonitorError("Acesso negado pelo Home Assistant. Confira o token.") from None
        raise MonitorError(f"Erro do Home Assistant (HTTP {err.code}).") from None
    except (URLError, TimeoutError):
        raise MonitorError("Sem conexão com o Home Assistant.") from None


def to_float(val):
    if val is None:
        return None
    try:
        f = float(val)
        return f if math.isfinite(f) else None
    except (TypeError, ValueError):
        return None


def first_sensor(sensors, *keys):
    for key in keys:
        if key in sensors:
            return sensors[key]
    return None


def resolve_power_watts(realtime_w, compressor_w):
    if compressor_w is None:
        return realtime_w
    if realtime_w is None:
        return compressor_w
    # Models missing from midea-local's AC_EXCEPTIONS (e.g. 00000Q1A/00000Q1D)
    # decode C1/0x44 realtime_power as BCD instead of binary (~25-40% of real W).
    # C1/0x47 compressor_power is a plain binary integer in W. Total power cannot
    # be below compressor power, so max() fixes affected units now and uses full
    # realtime_power automatically if Home Assistant fixes decoding later.
    return max(realtime_w, compressor_w)


def get_climates(settings):
    states = ha_request(settings, "/api/states")
    if not isinstance(states, list):
        return []
    sensors = {}
    selectors = {}
    for item in states:
        if not isinstance(item, dict):
            continue
        sid = str(item.get("entity_id") or "")
        if sid.startswith("select."):
            selectors[sid] = item
        if not sid.startswith("sensor."):
            continue
        val = to_float(item.get("state"))
        if val is not None:
            attrs = item.get("attributes") or {}
            if attrs.get("unit_of_measurement") == "kW":
                val *= 1000.0
            sensors[sid.lower()] = val

    climates = []
    for item in states:
        if not isinstance(item, dict):
            continue
        eid = str(item.get("entity_id") or "")
        if not eid.startswith("climate."):
            continue
        attrs = item.get("attributes") or {}
        fname = str(attrs.get("friendly_name") or eid)
        slug = eid[len("climate."):].lower()
        state = str(item.get("state") or "off")
        is_on = state.lower() not in ("off", "unavailable", "unknown")

        raw_hvac = [str(x) for x in (attrs.get("hvac_modes") or ["off", "cool", "auto", "dry", "heat", "fan_only"])]
        ordered_hvac = [m for m in HVAC_ORDER if m in raw_hvac] + [m for m in raw_hvac if m not in HVAC_ORDER]

        fan_modes = [str(x) for x in (attrs.get("fan_modes") or ["auto", "silent", "low", "medium", "high", "full"])]
        swing_modes = [str(x) for x in (attrs.get("swing_modes") or [])]
        swing_mode = str(attrs.get("swing_mode") or "")
        # The Midea integration exposes fixed angles as separate select entities.
        airflow = {}
        for axis in AIRFLOW_AXES:
            select_id = f"select.{slug}_airflow_{axis}"
            selector = selectors.get(select_id)
            if selector:
                position = selector.get("state") or "unknown"
                options = (selector.get("attributes") or {}).get("options") or []
                airflow[axis] = {
                    "entity_id": select_id,
                    "available": position != "unavailable",
                    "position": position,
                    "label": AIRFLOW_LABELS.get(position, {
                        "unknown": "Sem leitura",
                        "unavailable": "Indisponível",
                    }.get(position, position)),
                    "options": [{"value": o, "label": AIRFLOW_LABELS.get(o, o)} for o in options],
                }
        preset_modes = [str(x) for x in (attrs.get("preset_modes") or ["none", "eco", "boost", "sleep", "comfort", "away"])]

        temp_step = to_float(attrs.get("target_temp_step")) or 1.0
        if temp_step <= 0 or temp_step > 2:
            temp_step = 1.0

        cur_temp = to_float(attrs.get("current_temperature"))
        target_temp = to_float(attrs.get("temperature"))
        if target_temp is None:
            target_temp = 24.0
        min_temp = to_float(attrs.get("min_temp")) or 16.0
        max_temp = to_float(attrs.get("max_temp")) or 30.0

        realtime_w = first_sensor(
            sensors,
            f"sensor.{slug}_potencia_em_tempo_real",
            f"sensor.{slug}_realtime_power",
        )
        compressor_w = first_sensor(
            sensors,
            f"sensor.{slug}_potencia_do_compressor",
            f"sensor.{slug}_compressor_power",
        )
        power_w = resolve_power_watts(realtime_w, compressor_w)
        cur_kwh = first_sensor(
            sensors,
            f"sensor.{slug}_consumo_atual_de_energia",
            f"sensor.{slug}_current_energy_consumption",
        )
        tot_kwh = first_sensor(
            sensors,
            f"sensor.{slug}_consumo_total_de_energia",
            f"sensor.{slug}_total_energy_consumption",
        )

        climates.append({
            "entity_id": eid,
            "friendly_name": fname,
            "short_name": short_room_name(fname),
            "state": state,
            "state_label": mode_label(state),
            "mode_color": mode_color(state),
            "is_on": is_on,
            "current_temp": cur_temp,
            "current_temp_text": f"{fmt_pt(cur_temp, 1)} °C" if cur_temp is not None else "—",
            "target_temp": target_temp,
            "target_temp_text": f"{fmt_pt(target_temp, 0)} °C",
            "min_temp": min_temp,
            "max_temp": max_temp,
            "temp_step": temp_step,
            "hvac_modes": [{"value": m, "label": mode_label(m), "color": "#64748b" if m == "off" else mode_color(m)} for m in ordered_hvac],
            "fan_mode": str(attrs.get("fan_mode") or "auto"),
            "fan_modes": [{"value": f, "label": fan_label(f)} for f in fan_modes],
            "swing_mode": swing_mode,
            "swing_label": swing_label(swing_mode),
            "swing_modes": [{"value": s, "label": swing_label(s)} for s in swing_modes],
            "airflow": airflow,
            "preset_mode": str(attrs.get("preset_mode") or "none"),
            "preset_modes": [{"value": p, "label": preset_label(p)} for p in preset_modes],
            "power_watts": power_w,
            "power_text": format_watts(power_w),
            "current_energy_kwh": cur_kwh,
            "current_energy_text": f"{fmt_pt(cur_kwh, 2)} kWh" if cur_kwh is not None else "",
            "total_energy_kwh": tot_kwh,
            "total_energy_text": f"{fmt_pt(tot_kwh, 1)} kWh" if tot_kwh is not None else "",
        })

    order = normalize_room_order(settings.get("room_order"))
    order_index = {eid: idx for idx, eid in enumerate(order)}
    climates.sort(key=lambda c: (order_index.get(c["entity_id"], len(order_index)), c["short_name"].casefold()))
    return climates


def build_snapshot():
    settings = load_settings()
    configured = bool(settings["url"] and settings["token"])
    if not configured:
        return {
            "configured": False,
            "error": "Configure o Home Assistant.",
            "compact_text": "Ar · Config",
            "icon_color": "#94a3b8",
            "active_count": 0,
            "climates": [],
            "total_watts": 0.0,
            "total_watts_text": "—",
            "tooltip": "Configure o endereço e o token do Home Assistant.",
            "updated_at": datetime.now().strftime("%H:%M:%S"),
        }

    try:
        climates = get_climates(settings)
    except MonitorError as err:
        return {
            "configured": True,
            "error": str(err),
            "compact_text": "Ar · Offline",
            "icon_color": "#f87171",
            "active_count": 0,
            "climates": [],
            "total_watts": 0.0,
            "total_watts_text": "—",
            "tooltip": str(err),
            "updated_at": datetime.now().strftime("%H:%M:%S"),
        }

    active = [c for c in climates if c["is_on"]]
    watts_list = [c["power_watts"] for c in climates if c["power_watts"] is not None]
    has_watts = len(watts_list) > 0
    total_w = sum(watts_list) if has_watts else 0.0
    total_w_text = format_watts(total_w) if has_watts else "—"

    if not climates:
        compact_text = "Ar · Nenhum"
        ic_color = "#94a3b8"
    elif not active:
        w_part = f" · {total_w_text}" if has_watts else ""
        compact_text = f"Ar: Off{w_part}"
        ic_color = "#94a3b8"
    elif len(active) == 1:
        on = active[0]
        w_part = f" · {on['power_text']}" if on["power_watts"] is not None else ""
        compact_text = f"{on['short_name']} {fmt_pt(on['target_temp'], 0)}°{w_part}"
        ic_color = on["mode_color"]
    else:
        w_part = f" · {total_w_text}" if has_watts else ""
        compact_text = f"Ar: {len(active)} on{w_part}"
        ic_color = active[0]["mode_color"]

    lines = []
    for c in climates:
        amb = f"{fmt_pt(c['current_temp'], 1)}°C" if c["current_temp"] is not None else "—"
        st = f"{c['state_label']} ({fmt_pt(c['target_temp'], 0)}°C)" if c["is_on"] else "Desligado"
        pw = f" · {c['power_text']}" if c["power_watts"] is not None else ""
        lines.append(f"{c['friendly_name']}: {st} · Amb {amb}{pw}")

    return {
        "configured": True,
        "error": "",
        "compact_text": compact_text,
        "icon_color": ic_color,
        "active_count": len(active),
        "climates": climates,
        "total_watts": total_w,
        "total_watts_text": total_w_text,
        "tooltip": "\n".join(lines) if lines else "Nenhum ar-condicionado encontrado no Home Assistant.",
        "updated_at": datetime.now().strftime("%H:%M:%S"),
    }


def call_climate_service(service, payload_json):
    settings = load_settings()
    payload = json.loads(payload_json)
    ha_request(settings, f"/api/services/climate/{service}", method="POST", payload=payload)
    time.sleep(0.45)
    return build_snapshot()


def set_swing(target, mode):
    settings = load_settings()
    climates = get_climates(settings)
    targets = [
        c for c in climates
        if c["is_on"] and (target == c["entity_id"] or (target == "all" and c["swing_modes"]))
    ]
    if not targets:
        raise MonitorError("Nenhum aparelho ligado disponível para ajustar as aletas.")
    if any(mode not in [option["value"] for option in c["swing_modes"]] for c in targets):
        raise MonitorError("Essa opção de aleta não está disponível em todos os aparelhos selecionados.")

    entities = [c["entity_id"] for c in targets if c["swing_mode"] != mode]
    if entities:
        ha_request(
            settings,
            "/api/services/climate/set_swing_mode",
            method="POST",
            payload={"entity_id": entities, "swing_mode": mode},
        )
        time.sleep(0.45)
    return build_snapshot()


def set_airflow(target, axis, position):
    if axis not in AIRFLOW_AXES:
        raise MonitorError("Direção da aleta inválida.")
    settings = load_settings()
    climates = get_climates(settings)
    selectors = [
        c["airflow"][axis] for c in climates
        if c["is_on"] and (target == "all" or target == c["entity_id"])
        and axis in c["airflow"] and c["airflow"][axis]["available"]
    ]
    if not selectors:
        raise MonitorError("Nenhum aparelho ligado com ajuste disponível nessa direção.")
    if any(not any(o["value"] == position for o in s["options"]) for s in selectors):
        raise MonitorError("Essa posição não está disponível em todos os aparelhos selecionados.")

    entities = [s["entity_id"] for s in selectors if s["position"] != position]
    if entities:
        ha_request(
            settings,
            "/api/services/select/select_option",
            method="POST",
            payload={"entity_id": entities, "option": position},
        )
        time.sleep(0.45)
    result = build_snapshot()
    if entities and not result["error"]:
        confirmed = {
            c["airflow"][axis]["entity_id"] for c in result["climates"]
            if axis in c["airflow"] and c["airflow"][axis]["position"] == position
        }
        result["message"] = (
            "Posição confirmada pelo Home Assistant." if confirmed.issuperset(entities)
            else "Comando enviado. A posição ainda não foi confirmada pelo aparelho."
        )
    return result


def set_room_order(order_json):
    try:
        raw = json.loads(order_json)
    except ValueError:
        raise MonitorError("Ordem dos ambientes inválida.") from None
    if not isinstance(raw, list):
        raise MonitorError("Ordem dos ambientes inválida.")
    ids = normalize_room_order(raw)
    if not ids:
        raise MonitorError("Ordem dos ambientes inválida.")

    settings = load_settings()
    previous = normalize_room_order(settings.get("room_order"))
    settings["room_order"] = ids + [eid for eid in previous if eid not in ids]
    try:
        save_settings(settings)
    except OSError:
        raise MonitorError("Não foi possível salvar a ordem dos ambientes.") from None
    return build_snapshot()


def turn_off_all():
    settings = load_settings()
    climates = get_climates(settings)
    for c in climates:
        if c["is_on"]:
            ha_request(
                settings,
                "/api/services/climate/set_hvac_mode",
                method="POST",
                payload={"entity_id": c["entity_id"], "hvac_mode": "off"},
            )
    time.sleep(0.5)
    return build_snapshot()


def configure_dialog():
    from PySide6.QtWidgets import (
        QApplication, QDialog, QDialogButtonBox, QFormLayout, QLabel, QLineEdit, QMessageBox,
    )

    app = QApplication([])
    settings = load_settings()
    dialog = QDialog()
    dialog.setWindowTitle("Monitor Ar Midea · Home Assistant")
    dialog.setMinimumWidth(480)
    form = QFormLayout(dialog)

    url_edit = QLineEdit(settings["url"])
    url_edit.setPlaceholderText("http://homeassistant.local:8123")
    form.addRow("Endereço do Home Assistant", url_edit)

    token_edit = QLineEdit(settings["token"])
    token_edit.setEchoMode(QLineEdit.EchoMode.Password)
    form.addRow("Token de longa duração", token_edit)

    note = QLabel("Se o Monitor Solar já estiver configurado, o endereço e o token são importados automaticamente.")
    note.setWordWrap(True)
    form.addRow(note)

    def submit():
        current_order = load_settings().get("room_order", [])
        next_settings = {
            "url": url_edit.text().strip().rstrip("/"),
            "token": token_edit.text().strip(),
            "room_order": current_order,
        }
        try:
            validate_settings(next_settings)
            save_settings(next_settings)
        except MonitorError as err:
            QMessageBox.warning(dialog, "Monitor Ar Midea", str(err))
            return
        except OSError:
            QMessageBox.warning(dialog, "Monitor Ar Midea", "Não foi possível salvar as configurações.")
            return
        dialog.accept()

    buttons = QDialogButtonBox(QDialogButtonBox.StandardButton.Save | QDialogButtonBox.StandardButton.Cancel)
    form.addRow(buttons)
    buttons.accepted.connect(submit)
    buttons.rejected.connect(dialog.reject)
    return 0 if dialog.exec() == QDialog.DialogCode.Accepted else 1


def main(argv):
    if argv == ["--configure"]:
        return configure_dialog()
    try:
        if len(argv) == 3 and argv[0] == "--service":
            result = call_climate_service(argv[1], argv[2])
        elif len(argv) == 3 and argv[0] == "--set-swing":
            result = set_swing(argv[1], argv[2])
        elif len(argv) == 4 and argv[0] == "--set-airflow":
            result = set_airflow(argv[1], argv[2], argv[3])
        elif len(argv) == 2 and argv[0] == "--set-order":
            result = set_room_order(argv[1])
        elif argv == ["--turn-off-all"]:
            result = turn_off_all()
        else:
            result = build_snapshot()
    except MonitorError as err:
        result = build_snapshot()
        result["error"] = str(err)
    except Exception as err:
        result = {
            "configured": True,
            "error": f"Erro: {err}",
            "compact_text": "Ar · Erro",
            "icon_color": "#f87171",
            "active_count": 0,
            "climates": [],
            "total_watts": 0.0,
            "total_watts_text": "—",
            "tooltip": str(err),
            "updated_at": datetime.now().strftime("%H:%M:%S"),
        }
    print(json.dumps(result, ensure_ascii=False, allow_nan=False))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
