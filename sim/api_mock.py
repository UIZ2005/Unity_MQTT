"""API REST provisional de Andoke (solo para pruebas)."""
import argparse, json, uuid, zlib
from pathlib import Path
from flask import Flask, jsonify, request, send_file

app = Flask(__name__)
STORE = Path(__file__).parent / "api_data"
INDEX = STORE / "index.json"
TOKEN = "andoke-test-token"

def load():
    return json.loads(INDEX.read_text()) if INDEX.exists() else []

def save(items):
    INDEX.write_text(json.dumps(items, indent=2))

@app.before_request
def auth():
    if request.headers.get("Authorization") != f"Bearer {TOKEN}":
        return jsonify(error="no autorizado"), 401

@app.get("/api/audios")
def listar():
    return jsonify(load())

@app.post("/api/audios")
def subir():
    f = request.files.get("file")
    if not f or not f.filename.lower().endswith((".mp3", ".wav")):
        return jsonify(error="se espera un .mp3 o .wav en el campo 'file'"), 400
    data = f.read()
    aid = uuid.uuid4().hex[:8]
    name = Path(f.filename).name
    (STORE / aid).write_bytes(data)
    item = {"id": aid, "name": name, "size": len(data),
            "crc32": f"{zlib.crc32(data):08x}", "url": f"/api/audios/{aid}/file"}
    save(load() + [item])
    return jsonify(item), 201

@app.get("/api/audios/<aid>/file")
def descargar(aid):
    item = next((a for a in load() if a["id"] == aid), None)
    if not item:
        return jsonify(error="no existe"), 404
    return send_file(STORE / aid, as_attachment=True, download_name=item["name"])

@app.delete("/api/audios/<aid>")
def borrar(aid):
    items = load()
    if not any(a["id"] == aid for a in items):
        return jsonify(error="no existe"), 404
    save([a for a in items if a["id"] != aid])
    (STORE / aid).unlink(missing_ok=True)
    return "", 204

if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--host", default="127.0.0.1", help="0.0.0.0 para exponer en la red local")
    p.add_argument("--port", type=int, default=8000)
    a = p.parse_args()
    STORE.mkdir(exist_ok=True)
    app.run(host=a.host, port=a.port, threaded=True)
