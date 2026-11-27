// Capture the real WebGL player in an isolated Playwright browser.
const { chromium } = require("playwright");
const { mkdir, writeFile, rename } = require("node:fs/promises");
const path = require("node:path");

async function capture() {
    const [url, directory] = process.argv.slice(2);
    if (!url || !directory) throw new Error("Usage: node capture.cjs URL CAPTURE_DIR");
    await mkdir(directory, { recursive: true });
    const browser = await chromium.launch({
        channel: "chrome",
        headless: true,
        args: ["--autoplay-policy=no-user-gesture-required", "--window-size=1440,900"],
    });
    try {
        const width = 1280;
        const height = 630;
        const viewportHeight = 720;
        const scale = Math.sqrt(width / 1280 * height / 720);
        const context = await browser.newContext({
            viewport: { width, height: viewportHeight },
            hasTouch: true,
            recordVideo: { dir: directory, size: { width, height: viewportHeight } },
        });
        const page = await context.newPage();
        const start = Date.now();
        const marks = {};
        const errors = [];
        const silence = ms => page.waitForTimeout(ms);
        const mark = name => {
            (marks[name] ??= []).push((Date.now() - start) / 1000);
            console.log(name, marks[name].at(-1));
        };
        page.on("pageerror", error => {
            if (!error.message.includes("not valid for pointer lock")) errors.push(error.message);
        });
        await page.goto(url, { waitUntil: "load" });
        await page.addStyleTag({content: `
            html,body { margin:0!important; width:100%; height:100%; overflow:hidden; background:#080c19 }
            #unity-container { position:absolute!important; inset:0!important; transform:none!important; width:100%!important; height:${height}px!important }
            #unity-canvas { display:block; width:100%!important; height:100%!important }
            #unity-footer { display:none!important }
        `});
        await page.waitForFunction(() => document.querySelector("#unity-loading-bar")?.style.display === "none", { timeout: 90000 });
        await silence(5200);
        mark("lobby");
        const clip = {x: 0, y: 0, width, height};
        await page.screenshot({path: path.join(directory, "lobby.png"), clip});
        await silence(11800);
        await page.touchscreen.tap(224 * scale, height * .5 + 36.5 * scale);
        await silence(1700);
        mark("torpora");
        await page.keyboard.press("Digit1");
        await page.screenshot({path: path.join(directory, "practice.png"), clip});
        const cast = async name => {
            mark(name);
            // The cast control exercises the same action and works without headless pointer lock.
            await page.touchscreen.tap(width - 132 * scale, height - 98.5 * scale);
            await silence(1250);
        };
        const move = async (key, ms) => {
            await page.keyboard.down(key);
            await silence(ms);
            await page.keyboard.up(key);
        };
        await silence(1800);
        await cast("spark");
        await move("KeyW", 720);
        await silence(1700);
        await cast("spark");
        await move("KeyA", 300);
        await silence(2700);
        mark("mortis");
        await page.keyboard.press("Digit2");
        await silence(1550);
        await cast("scatter");
        await move("KeyD", 350);
        await silence(1100);
        await cast("scatter");
        await silence(1500);
        await cast("scatter");
        await silence(2100);
        mark("ward");
        await silence(2350);
        mark("guardian");
        await page.keyboard.press("KeyQ");
        await silence(1250);
        await page.screenshot({path: path.join(directory, "ward.png"), clip});
        await move("KeyW", 630);
        await silence(7000);
        mark("walk");
        await move("KeyW", 2100);
        await silence(2600);
        await move("KeyD", 480);
        await silence(5200);
        const video = page.video();
        await context.close();
        await rename(await video.path(), path.join(directory, "practice.webm"));
        await writeFile(path.join(directory, "marks.json"), JSON.stringify(marks, null, 2));
        if (errors.length) throw new Error(errors.join("\n"));
    } finally {
        await browser.close();
    }
}

capture().catch(error => { console.error(error); process.exitCode = 1; });
