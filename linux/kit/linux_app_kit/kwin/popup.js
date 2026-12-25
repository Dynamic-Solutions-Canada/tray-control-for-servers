// Puts one app's tray popup beside its tray icon and closes it when the user clicks elsewhere. The app's own id is
// filled in when it is loaded; other windows are never touched. The place of the click is in the popup's title.
(function () {
    var GAP = 8;           // kept free around the popup
    var NEAR_EDGE = 16;    // how close to a panel a click counts as on it

    function clickOf(window) {
        if (String(window.resourceClass) !== '@APP_ID@') return null;
        var match = /^tray-popup (-?\d+) (-?\d+) (native|logical)$/.exec(window.caption);
        return match ? {x: Number(match[1]), y: Number(match[2]), isNative: match[3] === 'native'} : null;
    }

    // The screen that was clicked, and where in the desktop's logical units.
    function locate(click) {
        if (!click.isNative) return {output: workspace.screenAt(click), x: click.x, y: click.y};
        for (var i = 0; i < workspace.screens.length; i++) {
            var output = workspace.screens[i], bounds = output.geometry, scale = output.devicePixelRatio || 1;
            var x = bounds.x + (click.x - bounds.x) / scale, y = bounds.y + (click.y - bounds.y) / scale;
            if (x >= bounds.x && x < bounds.x + bounds.width && y >= bounds.y && y < bounds.y + bounds.height) {
                return {output: output, x: x, y: y};
            }
        }
        return {output: workspace.activeScreen, x: click.x, y: click.y};
    }

    function place(window) {
        var click = clickOf(window);
        if (!click) return;
        var at = locate(click);
        if (!at.output) return;

        // The area is the screen without its panels, so where it stops short of the screen there is a panel.
        var area = workspace.clientArea(KWin.PlacementArea, at.output, workspace.currentDesktop);
        var screen = workspace.clientArea(KWin.ScreenArea, at.output, workspace.currentDesktop);
        var width = Math.min(window.frameGeometry.width, area.width - 2 * GAP);
        var height = Math.min(window.frameGeometry.height, area.height - 2 * GAP);
        var right = area.x + area.width, bottom = area.y + area.height;

        // Above the click, unless a panel at another edge was clicked.
        var x = at.x - width / 2, y = at.y - height - GAP;
        if (area.x > screen.x && at.x <= area.x + NEAR_EDGE) {
            x = area.x + GAP;
            y = at.y - height / 2;
        } else if (right < screen.x + screen.width && at.x >= right - NEAR_EDGE) {
            x = right - width - GAP;
            y = at.y - height / 2;
        } else if (at.y <= area.y + NEAR_EDGE) {
            y = area.y + GAP;
        } else if (at.y >= bottom - NEAR_EDGE) {
            y = bottom - height - GAP;
        }

        window.frameGeometry = {
            x: Math.round(Math.max(area.x + GAP, Math.min(right - width - GAP, x))),
            y: Math.round(Math.max(area.y + GAP, Math.min(bottom - height - GAP, y))),
            width: width,
            height: height
        };
    }

    function adopt(window) {
        if (!clickOf(window)) return;
        window.skipTaskbar = true;
        window.skipPager = true;
        window.skipSwitcher = true;
        window.keepAbove = true;
        place(window);
        workspace.activeWindow = window;   // so that clicking elsewhere takes the focus from it

        // Its content can change its size while it is open.
        var width = window.frameGeometry.width, height = window.frameGeometry.height;
        window.frameGeometryChanged.connect(function () {
            var now = window.frameGeometry;
            if (now.width !== width || now.height !== height) {
                width = now.width;
                height = now.height;
                place(window);
            }
        });
    }

    function belongsTo(window, popup) {
        for (var current = window; current; current = current.transientFor) {
            if (current === popup) return true;
        }
        return false;
    }

    workspace.windowAdded.connect(adopt);
    workspace.windowActivated.connect(function (active) {
        if (!active) return;   // between two windows
        workspace.windowList().forEach(function (window) {
            if (clickOf(window) && !belongsTo(active, window)) window.closeWindow();
        });
    });
})();
