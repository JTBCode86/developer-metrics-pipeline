"""Gera os GIFs de demonstração do README (front-end, data lake, dashboard do Grafana e aba de observabilidade).

Pré-requisitos: stack no ar (`docker compose up --build -d`) e
`pip install playwright pillow && python -m playwright install chromium`.
Uso: python docs/demo/capture.py [frontend] [datalake] [observability] [portal-observability]
(sem argumentos, gera todos)
"""
import io
import pathlib
import subprocess
import time

from PIL import Image
from playwright.sync_api import sync_playwright

OUT = pathlib.Path(__file__).resolve().parent.parent / "images"
WIDTH, HEIGHT = 1100, 650


class Recorder:
    def __init__(self, page):
        self.page = page
        self.frames = []

    def snap(self, hold=1):
        image = Image.open(io.BytesIO(self.page.screenshot())).convert("RGB")
        self.frames.extend([image] * hold)

    def wait(self, seconds, step=0.25):
        end = time.monotonic() + seconds
        while time.monotonic() < end:
            self.snap()
            time.sleep(step)

    def save(self, name, frame_ms, colors=128, dither=Image.Dither.FLOYDSTEINBERG, disposal=2):
        OUT.mkdir(parents=True, exist_ok=True)
        frames = [f.quantize(colors=colors, method=Image.Quantize.MEDIANCUT, dither=dither) for f in self.frames]
        frames[0].save(
            OUT / name, save_all=True, append_images=frames[1:],
            duration=frame_ms, loop=0, optimize=True, disposal=disposal,
        )
        print(f"{name}: {len(frames)} frames")


def frontend_demo(browser):
    page = browser.new_page(viewport={"width": WIDTH, "height": HEIGHT})
    rec = Recorder(page)
    page.goto("http://localhost:3000")
    rec.wait(2.5)
    page.click("role=tab[name='Desenvolvedor']")
    rec.wait(1)

    page.click("input")
    for character in "jean-dev":
        page.keyboard.type(character)
        rec.snap()
    rec.snap(hold=3)
    page.keyboard.press("Enter")
    page.wait_for_selector("table")
    rec.wait(2.5)

    page.mouse.wheel(0, 400)
    rec.wait(2)

    page.mouse.wheel(0, -800)
    page.fill("input", "")
    for character in "sem-dados":
        page.keyboard.type(character)
        rec.snap()
    page.keyboard.press("Enter")
    page.wait_for_selector("text=Nenhuma métrica")
    rec.wait(2)
    rec.save("frontend-demo.gif", frame_ms=250)
    page.close()


def datalake_demo(browser):
    page = browser.new_page(viewport={"width": WIDTH, "height": HEIGHT})
    rec = Recorder(page)
    page.goto("http://localhost:3000")
    page.click("text=Data lake")
    rec.wait(1.5)

    page.click("text=Usar o dia dos dados de exemplo")
    rec.snap(hold=4)
    page.click("text=Consultar")
    page.wait_for_selector("table")
    rec.wait(3)

    page.click("input[placeholder=todos]")
    for character in "jean-dev":
        page.keyboard.type(character)
        rec.snap()
    page.select_option("select", "commits")
    rec.snap(hold=3)
    page.click("text=Consultar")
    page.wait_for_selector("text=2 evento(s)")
    rec.wait(3)
    rec.save("datalake-demo.gif", frame_ms=250)
    page.close()


def send_traffic():
    script = (
        "for i in $(seq 1 90); do "
        "id=$(cat /proc/sys/kernel/random/uuid); "
        "awslocal sqs send-message --queue-url http://localhost:4566/000000000000/raw-events "
        "--message-body \"{\\\"event_id\\\":\\\"$id\\\",\\\"developer_id\\\":\\\"dev-$((i%5))\\\","
        "\\\"metric_type\\\":\\\"commits\\\",\\\"value\\\":3,\\\"repository\\\":\\\"demo/repo\\\","
        "\\\"timestamp\\\":\\\"2026-11-30T10:00:00Z\\\"}\" >/dev/null; "
        "if [ $((i%15)) -eq 0 ]; then awslocal sqs send-message "
        "--queue-url http://localhost:4566/000000000000/raw-events "
        "--message-body \"{\\\"event_id\\\":\\\"invalido\\\",\\\"metric_type\\\":\\\"commits\\\"}\" >/dev/null; fi; "
        "sleep 0.4; done"
    )
    return subprocess.Popen(["docker", "compose", "exec", "-T", "localstack", "sh", "-c", script])


def observability_demo(browser):
    page = browser.new_page(viewport={"width": 1280, "height": 880})
    rec = Recorder(page)
    page.goto("http://localhost:3001/d/developer-metrics-pipeline?kiosk&from=now-5m&to=now&refresh=5s")
    page.wait_for_selector("text=Serviços no ar", timeout=30000)
    rec.wait(3, step=1)

    traffic = send_traffic()
    for _ in range(45):
        rec.snap()
        time.sleep(1.5)
    traffic.wait(timeout=120)
    OUT.mkdir(parents=True, exist_ok=True)
    page.screenshot(path=OUT / "grafana-dashboard.png")
    rec.save("observability-demo.gif", frame_ms=250, colors=96)
    page.close()


def portal_observability_demo(browser):
    subprocess.run(["docker", "compose", "stop", "processor-service"], check=True, capture_output=True)
    try:
        page = browser.new_page(viewport={"width": WIDTH, "height": 800})
        rec = Recorder(page)
        page.goto("http://localhost:3000")
        page.click("text=Observabilidade")
        rec.wait(2)
        page.wait_for_selector(".alert", timeout=120000)
        rec.wait(3)
        page.mouse.wheel(0, 500)
        rec.wait(4)
        rec.save("portal-observability-demo.gif", frame_ms=250, colors=96)
        page.close()
    finally:
        subprocess.run(["docker", "compose", "start", "processor-service"], check=True, capture_output=True)


def flow_demo(browser):
    """Animação do fluxo de um evento; não precisa da stack no ar."""
    page = browser.new_page(viewport={"width": 1200, "height": 660})
    rec = Recorder(page)
    page.goto((pathlib.Path(__file__).resolve().parent / "flow.html").as_uri())
    duration = page.evaluate("window.DURATION")
    step = 0.15
    t = 0.0
    while t < duration:
        page.evaluate(f"setT({t})")
        rec.snap()
        t += step
    rec.snap(hold=6)
    rec.frames = [frame.resize((900, 495), Image.LANCZOS) for frame in rec.frames]
    rec.save("flow-demo.gif", frame_ms=int(step * 1000), colors=48, dither=Image.Dither.NONE, disposal=1)
    page.close()


DEMOS = {
    "frontend": frontend_demo,
    "datalake": datalake_demo,
    "observability": observability_demo,
    "portal-observability": portal_observability_demo,
    "flow": flow_demo,
}

if __name__ == "__main__":
    import sys

    selected = sys.argv[1:] or [name for name in DEMOS if name not in ("portal-observability",)] + ["portal-observability"]
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch()
        for name in selected:
            DEMOS[name](browser)
        browser.close()
