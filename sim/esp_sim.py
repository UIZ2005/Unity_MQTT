"""Simulador de nodos ESP32. Cada zona es un cliente MQTT con su propia 'SD' en disco."""
import argparse, json, queue, random, threading, time, urllib.request, zlib
from pathlib import Path
import paho.mqtt.client as mqtt

SD_ROOT = Path(__file__).parent / "sim_sd"

class Node:
    def __init__(self, name, args):
        self.name, self.args = name, args
        self.state, self.track, self.volume, self.mode = "stopped", "", 50, "manual"
        self.bad_crc = False
        self.alive = True
        self.sd = SD_ROOT / name
        self.sd.mkdir(parents=True, exist_ok=True)
        self.jobs = queue.Queue()
        self.client = None
        threading.Thread(target=self.worker, daemon=True).start()
        self.connect()

    def topic(self, leaf):
        return f"andoke/{self.name}/{leaf}"

    def connect(self):
        c = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id=f"sim-{self.name}")
        c.username_pw_set(self.args.user, self.args.password)
        c.will_set(self.topic("status"), json.dumps({"online": False}), qos=1, retain=True)
        c.on_connect = self.on_connect
        c.on_message = self.on_message
        c.connect_async(self.args.broker, self.args.port, keepalive=10)
        c.loop_start()
        self.client, self.alive = c, True

    def on_connect(self, client, userdata, flags, reason_code, properties):
        if reason_code.is_failure:
            print(f"[{self.name}] conexion rechazada: {reason_code}")
            return
        client.subscribe([(self.topic("cmd"), 1), ("andoke/all/cmd", 1)])
        print(f"[{self.name}] conectado")
        self.status()

    def publish(self, leaf, body, retain=False):
        self.client.publish(self.topic(leaf), json.dumps(body), qos=1, retain=retain)

    def status(self):
        self.publish("status", {
            "online": True, "state": self.state, "track": self.track,
            "volume": self.volume, "mode": self.mode,
            "rssi": random.randint(-70, -45),
            "files": sorted(p.name for p in self.sd.iterdir() if p.suffix != ".part"),
        }, retain=True)

    def ack(self, cid, error=None):
        self.publish("ack", {"id": cid, "ok": error is None, "error": error})

    def on_message(self, client, userdata, msg):
        try:
            m = json.loads(msg.payload)
            cid, cmd = m["id"], m["cmd"]
        except Exception as e:
            print(f"[{self.name}] JSON invalido: {e}")
            return
        print(f"[{self.name}] <- {msg.topic} {msg.payload.decode()}")
        error = None
        if cmd == "play":
            track = m.get("track") or self.track
            if track and (self.sd / Path(track).name).exists():
                self.state, self.track = "playing", track
            else:
                error = "archivo no esta en la SD"
        elif cmd == "pause":
            self.state = "paused"
        elif cmd == "stop":
            self.state = "stopped"
        elif cmd == "volume":
            v = m.get("value")
            if isinstance(v, int) and 0 <= v <= 100:
                self.volume = v
            else:
                error = "volumen fuera de rango 0-100"
        elif cmd == "set_mode" and m.get("mode") in ("auto", "manual"):
            self.mode = m["mode"]
        elif cmd == "delete_audio":
            f = self.sd / Path(m.get("track") or "_").name
            if f.is_file():
                f.unlink()
            else:
                error = "archivo no existe"
        elif cmd == "sync_sd":
            self.jobs.put(m)          # el ack llega al terminar
            return
        elif cmd == "reboot":
            self.ack(cid)
            threading.Thread(target=self.reboot, daemon=True).start()
            return
        else:
            error = "comando desconocido"
        self.ack(cid, error)
        self.status()

    def worker(self):
        while True:
            m = self.jobs.get()
            error = None
            for f in m.get("files", []):
                error = self.download(m["id"], f) or error
            self.ack(m["id"], error)
            self.status()

    def download(self, cid, f):
        name = Path(f["name"]).name
        def progress(state, pct, error=None):
            self.publish("sync_progress",
                         {"id": cid, "file": name, "state": state, "percent": pct, "error": error})
        part = self.sd / (name + ".part")
        try:
            req = urllib.request.Request(self.args.api + f["url"],
                                         headers={"Authorization": f"Bearer {self.args.token}"})
            crc, done, last = 0, 0, -10
            with urllib.request.urlopen(req, timeout=15) as r, open(part, "wb") as out:
                while chunk := r.read(4096):
                    out.write(chunk)
                    crc = zlib.crc32(chunk, crc)
                    done += len(chunk)
                    pct = min(99, done * 100 // max(1, f["size"]))
                    if pct >= last + 10:
                        last = pct
                        progress("downloading", pct)
                        time.sleep(self.args.delay)
            progress("verifying", 99)
            if self.bad_crc or f"{crc:08x}" != f["crc32"] or done != f["size"]:
                raise ValueError("error de CRC")
            part.replace(self.sd / name)
            progress("done", 100)
        except Exception as e:
            part.unlink(missing_ok=True)
            progress("error", 0, str(e))
            return f"{name}: {e}"

    def cut(self):
        """Corte brusco: sin DISCONNECT, para que el broker publique el testamento (LWT)."""
        self.alive = False
        c = self.client
        c.on_disconnect = None
        c.loop_stop()
        sock = c.socket()
        if sock:
            sock.close()

    def reboot(self):
        time.sleep(0.5)
        self.cut()
        time.sleep(3)
        self.state = "stopped"
        self.connect()

def main():
    p = argparse.ArgumentParser()
    p.add_argument("--broker", default="127.0.0.1")
    p.add_argument("--port", type=int, default=1883)
    p.add_argument("--user", default="andoke")
    p.add_argument("--password", default="andoke123")
    p.add_argument("--api", default="http://127.0.0.1:8000")
    p.add_argument("--token", default="andoke-test-token")
    p.add_argument("--zones", type=int, default=5)
    p.add_argument("--delay", type=float, default=0.2, help="pausa por cada 10%% descargado")
    args = p.parse_args()
    nodes = {f"zona{i}": Node(f"zona{i}", args) for i in range(1, args.zones + 1)}

    def heartbeat():
        while True:
            time.sleep(5)
            for n in nodes.values():
                if n.alive and n.client.is_connected():
                    n.status()
    threading.Thread(target=heartbeat, daemon=True).start()

    print("Ordenes: off zona3 | on zona3 | sensor zona2 | crc zona1 | salir")
    while True:
        try:
            parts = input().split()
        except EOFError:
            threading.Event().wait()
        except KeyboardInterrupt:
            break
        if parts == ["salir"]:
            break
        if len(parts) != 2 or parts[1] not in nodes:
            print("orden no reconocida")
            continue
        op, n = parts[0], nodes[parts[1]]
        if op == "off" and n.alive:
            n.cut()
        elif op == "on" and not n.alive:
            n.connect()
        elif op == "sensor":
            n.publish("sensor", {"type": "motion", "value": 1})
        elif op == "crc":
            n.bad_crc = not n.bad_crc
            print(f"fallo de CRC en {n.name}: {n.bad_crc}")

if __name__ == "__main__":
    main()
