"""Record only the local test page using a fresh headless Chromium context.

Run with Python Playwright and MS Edge, e.g.
python record-scroll-panes.py --output path/to/empty/directory
Review the regenerated fixtures before updating Fixtures/BrowserPanes.
"""
import argparse
import json
from pathlib import Path

from playwright.sync_api import sync_playwright


def record(destination: Path, channel: str) -> None:
    destination.mkdir(exist_ok=True, parents=True)
    if any(destination.iterdir()):
        raise SystemExit("Choose an empty output directory.")
    with sync_playwright() as runtime:
        browser = runtime.chromium.launch(channel=channel, headless=True)
        context = browser.new_context(viewport={"width": 1024, "height": 608}, device_scale_factor=1,
                                      offline=True, service_workers="block")
        page = context.new_page()
        page.goto(Path(__file__).with_name("scroll-panes.html").resolve().as_uri())
        page.evaluate("() => document.fonts.ready")
        area = page.locator("main").bounding_box()
        body = page.locator("#body")
        frames = []
        limit = body.evaluate("el => el.scrollHeight - el.clientHeight")
        for index, target in enumerate([*range(0, limit, 184), limit]):
            offset = body.evaluate("(el, top) => {el.scrollTop = top; return el.scrollTop;}", target)
            page.locator("#badge").evaluate("(el, n) => el.classList.toggle('live', !!(n % 2))", index)
            name = f"frame-{index:02d}.png"
            page.screenshot(path=destination / name)
            frames.append(dict(name=name, offset=offset))
            if index == 1:
                comments = page.locator("#comments")
                side_shift = comments.evaluate("el => {el.scrollTop = 133; return el.scrollTop;}")
                assert body.evaluate("el => el.scrollTop") == offset
                page.screenshot(path=destination / "other-pane.png")
                comments.evaluate("el => el.scrollTop = 0")
        assert frames[-1]["offset"] == limit and len(frames) >= 3
        # Ask the browser to lay out the full document pane once, independently of the frames.
        page.evaluate("""() => {
            document.querySelector('#badge').classList.remove('live');
            document.body.classList.add('expanded');
        }""")
        reference_area = page.locator("main").bounding_box()
        assert reference_area["height"] == area["height"] + limit
        page.screenshot(path=destination / "reference.png", clip=reference_area, full_page=True)
        metadata = dict(browser=browser.version, viewportWidth=1024, viewportHeight=608,
                        pane={key: int(value) for key, value in area.items()},
                        sideShift=side_shift, frames=frames)
        (destination / "manifest.json").write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        context.close()
        browser.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--channel", default="msedge")
    args = parser.parse_args()
    record(args.output, args.channel)
