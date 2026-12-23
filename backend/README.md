# Timeglow Player Reference Backend

Zero-dependency Python 3.10+ reference implementation of the Timeglow Player server protocol.

## Modules

| File | Purpose |
| --- | --- |
| `keyword_transport.py` | 12-bit UTF-8 / UTF-16-LE finite URL alphabet frame decoder with alternating phase replay protection (`KeywordChannels`). |
| `single_connection_transport.py` | Per-connection isolated transport receiver (`SingleConnectionChannels`, `ScopedSingleReceivers`). |
| `url_pool.py` | SQLite-backed 65,535-slot dynamic lease pool with FNV-1a 16-bit bucket lookup (`UrlPool`, `V2Registry`). |
| `reference_server.py` | Minimal runnable HTTP gateway exposing `/health`, `/v2/kt/*`, `/v2/lookup/{bucket}.json`, `/v3/status/{slot}.json`, and `/v3/play/{slot}.mp4` (`302 Found`). |
| `test_backend.py` | Unit and live HTTP end-to-end tests. |

## Run Tests

```bash
cd backend
python -m unittest -v test_backend.py
```

## Run Reference Gateway

```bash
cd backend
python reference_server.py
```

Environment variables:
- `TIMEGLOW_HOST` (default `127.0.0.1`)
- `TIMEGLOW_PORT` (default `8080`)
- `TIMEGLOW_POOL_DB` (default `timeglow_pool.sqlite3`)

> Note: This reference gateway intentionally ships with a safe `DemoProvider` only. Plug in your own lawful media catalog or API adapter in compliance with upstream platform terms and local copyright law.
