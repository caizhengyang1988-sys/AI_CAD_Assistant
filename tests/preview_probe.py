"""Render only the validated features in a disposable, offline browser."""
import json
import os
import sys
from pathlib import Path
from playwright.sync_api import sync_playwright

with sync_playwright() as pw:
    browser = pw.chromium.launch(executable_path=os.environ.get('CHROMIUM_PATH') or None, args=['--disable-gpu'])
    page = browser.new_page()
    page.context.set_offline(True)
    page.goto((Path(__file__).parents[1] / 'src/UI/index.html').as_uri())
    print(page.evaluate('features => PlanView.capture(features)', json.load(sys.stdin)))
    browser.close()
