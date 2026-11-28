// ==UserScript==
// @name         3DMGame: Forum Tab Titles
// @version      2026.11.28
// @license      none
// @description  Short tab titles on the 3DMGame 0day forum ("3DMGame", "3DMGame: Page N").
// @author       Kryzalin
// @match        *://bbs.3dmgame.com/forum-game0day-*.html
// @match        *://bbs.3dmgame.com/game0day
// @run-at       document-idle
// @grant        none
// @downloadURL  https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/3DMGame-%20Forum%20Tab%20Titles.user.js
// @updateURL    https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/3DMGame-%20Forum%20Tab%20Titles.user.js
// ==/UserScript==

(function () {
    'use strict';

    // =====================================================================================
    // Tab titles
    // =====================================================================================

    const path = location.pathname;

    if (path === '/game0day') {
        document.title = '3DMGame';
        return;
    }

    const page = path.match(/forum-game0day-(\d+)\.html/);
    if (page) document.title = `3DMGame: Page ${page[1]}`;
})();
