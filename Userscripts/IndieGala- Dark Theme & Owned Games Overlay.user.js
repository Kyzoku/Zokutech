// ==UserScript==
// @name         IndieGala: Dark Theme & Owned Games Overlay
// @version      2026.12.05.3
// @license      none
// @description  Dark Theme:
//               Full dark theme for the main IndieGala site (home, store, giveaways, menus).
//               Removes seasonal takeover backgrounds/banners.
//               Also covers bundle pages, the library, login/register, and Feudalife.
//
//               Owned Games Overlay:
//               Mark owned IndieGala freebies with an overlay ribbon.
// @author       Kryzalin
// @match        *://www.indiegala.com/*
// @match        *://indiegala.com/*
// @match        https://freebies.indiegala.com/*
// @match        https://feudalife.indiegala.com/*
// @grant        GM_addStyle
// @grant        GM_getValue
// @grant        GM_setValue
// @grant        GM_registerMenuCommand
// @run-at       document-start
// @downloadURL  https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/IndieGala-%20Dark%20Theme%20%26%20Owned%20Games%20Overlay.user.js
// @updateURL    https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/IndieGala-%20Dark%20Theme%20%26%20Owned%20Games%20Overlay.user.js
// ==/UserScript==

// ————————————————————————————————————————————————————————————
// IndieGala Dark Theme (www.indiegala.com)
// ————————————————————————————————————————————————————————————

(function IG_DarkTheme() {
    'use strict';

    // Main site only (freebies.indiegala.com is already dark)
    const host = location.hostname;
    if (host !== 'www.indiegala.com' && host !== 'indiegala.com') return;

    // =====================================================
    // Options
    // =====================================================

    // Set to true to put your old pixel background back behind the dark panels.
    const USE_BG_IMAGE = false;
    const BG_IMAGE     = 'https://i.imgur.com/URK97Un.jpeg';

    // =====================================================
    // Palette
    // =====================================================

    GM_addStyle(`
        :root {
            --igd-bg:      #121214;
            --igd-panel:   #1c1c20;
            --igd-panel-2: #26262b;
            --igd-border:  #34343a;
            --igd-text:    #e2e2e6;
            --igd-muted:   #9d9da6;
            --igd-accent:  #ff3d7f;
        }
    `);

    // =====================================================
    // Page Background
    // =====================================================

    GM_addStyle(`
        html, body, .body {
            background-color: var(--igd-bg) !important;
            background-image: ${USE_BG_IMAGE ? `url(${BG_IMAGE})` : 'none'} !important;
            background-attachment: fixed !important;
            color: var(--igd-text) !important;
        }

        section {
            background-image: none !important;
        }

        /* Seasonal "takeover" art (e.g. the Black Friday banner/background).
           The top banner is part of this image, so it goes too, and the
           180px gap the site reserves for it is removed. */
        html body .main-container-fixed-bg,
        html body .homepage-main-wrapper,
        html body .store-default-promo_sales_list-main-container {
            background-color: transparent !important;
            background-image: none !important;
        }

        html body .homepage-main-wrapper {
            padding-top: 0 !important;
        }

        /* Translucent white box the takeover puts behind the page content */
        html body .homepage {
            background: transparent !important;
        }
    `);

    // =====================================================
    // Text (site hard-codes #333 / #666 in many places)
    // =====================================================

    GM_addStyle(`
        a, a:hover,
        h1, h2, h3, h4, h5, h6, p, strong,
        .section-title, .section-view-more a,
        header.section-header .section-title,
        .main-container-fixed-bg header.section-header .section-title,
        .main-container-fixed-bg header.section-header .section-view-more a,
        .item-title, .item-title-span, .item-title a,
        .price, .main-list-results-item-price-new,
        .site-claim-top, .site-claim-bottom,
        .newsletter-form-left, .line-height-m, .link,
        .tab-menu-cont ul.header li a.selected,
        .pagination .page-link-cont span.current,
        nav.header-menu ul li ul li, nav.header-menu ul li ul li a,
        .main-submenu-big-left ul li,
        #main-menu-user .logged ul li.user-wallet .user-wallet-row span:last-child,
        .header-search .header-search-inner a,
        .plt-color-dark, .plt-color-black {
            color: var(--igd-text) !important;
        }

        .old-price, .price.right,
        header.section-header .section-subtitle,
        .item-platforms span,
        .homepage-big-lists-cont .list-cont .item-inner .item-platforms span,
        .item-title-span-unavailable,
        .item-cont span:not([class]) {
            color: var(--igd-muted) !important;
        }

        /* Keep the pink "free games" / "free giveaways" links pink */
        .site-claim a strong, .plt-color-emph {
            color: var(--igd-accent) !important;
        }

        .homepage-slider-cont .carousel-control-prev span,
        .homepage-slider-cont .carousel-control-next span {
            color: #fff !important;
        }
    `);

    // =====================================================
    // White Boxes -> Dark Panels
    // =====================================================

    GM_addStyle(`
        .main-list-item,
        .main-list-item .video-cont,
        .main-list-results-item figcaption,
        .homepage-crackerjack .main-list-item figcaption,
        .homepage-crackerjack-col-inner .main-list-item,
        .our-bundles-body .item-col .item-cont .info-box .info-box-left,
        .main-container-fixed-bg .homepage-big-lists-cont-resp .list-cont .item-cont .item-inner,
        .plt-background-fff, .plt-background-light-alt-3, .bg-white, .card,
        .main-submenu-big, .main-submenu-big-left, .main-submenu-big-right-inner,
        nav.main-menu ul li .main-submenu-small,
        nav.secondary-menu ul li .main-submenu-small,
        .header-search .results,
        .dropdown-menu, .modal-content, .popover, .info-popup,
        .adult-check-cover, .adult-check-inner-cont,
        .default-footer .footer-client-cont .left-frame,
        #cookie-policy-popup .popup-inner, .cookie-message-popup-inner {
            background-color: var(--igd-panel) !important;
            color: var(--igd-text) !important;
        }

        /* Section panels (html body prefix beats the takeover's "background: none !important") */
        html body .big-list-body,
        html body .site-claim-inner,
        .our-bundles-body,
        .newsletter-form,
        .homepage-blog-articles-cont {
            background-color: var(--igd-panel) !important;
            border: 1px solid var(--igd-border) !important;
            border-radius: 16px !important;
        }

        .big-list-body, .site-claim-inner, .newsletter-form {
            padding: 8px !important;
        }

        .big-list-body-col-inner-border {
            border-color: var(--igd-border) !important;
        }

        /* Menu hover rows */
        .main-submenu-big-left li a:hover,
        #main-menu-bundle .main-submenu-small a:hover,
        #main-menu-indies .main-submenu-small a:hover,
        #main-menu-more .main-submenu-small a:hover,
        .dropdown-item:hover, .dropdown-item:focus {
            background-color: var(--igd-panel-2) !important;
        }

        /* "No image" placeholders: darken instead of bright grey */
        figure.item-img, .items-list-item figure {
            background-color: #5a5a62 !important;
            background-blend-mode: multiply !important;
        }
    `);

    // =====================================================
    // Giveaways
    // =====================================================

    GM_addStyle(`
        .items-list-item-title,
        .items-list-item-data,
        .page-contents-list-submenu-current-level,
        .page-contents-list-submenu {
            background-color: var(--igd-panel) !important;
            color: var(--igd-text) !important;
        }

        .items-list-item-data {
            border-radius: 0 0 25px 25px !important;
        }

        /* White ticket "teeth" image -> dark */
        .items-list-item-tooth {
            filter: brightness(0.11) !important;
        }

        .items-list-item-type-not-guaranteed {
            background-color: #4a4a52 !important;
        }

        .page-contents-list-menu-inner,
        p.about-spam {
            background-color: var(--igd-panel) !important;
            border: 1px solid var(--igd-border) !important;
        }

        p.about-spam {
            border-radius: 12px !important;
        }
    `);

    // =====================================================
    // Bundle Pages (/bundle/*)
    // =====================================================

    GM_addStyle(`
        .bundle-page-timer-item,
        .bundle-page-tier-item-inner figcaption,
        .bundle-page-form-inner,
        .bundle-page-form-login-h-sep-text,
        .bundle-page-form-you-choose-amount-inner {
            background-color: var(--igd-panel) !important;
            color: var(--igd-text) !important;
        }
        .bundle-page-form-choose-amount-button a:not(.selected) {
            background-color: var(--igd-panel-2) !important;
            color: var(--igd-text) !important;
        }
        .bundle-page-form-proceed .text,
        .bundle-page-affiliation-program-row-2 {
            color: var(--igd-text) !important;
        }
    `);

    // =====================================================
    // Library / Profile (/library)
    // =====================================================

    GM_addStyle(`
        html body .main-container,
        html body .private-main-container {
            background-color: transparent !important;
        }

        .profile-private-page-library-img {
            background-color: var(--igd-panel-2) !important;
        }

        .profile-private-page-library-title-padding,
        .profile-private-page-library-title-padding-showcase,
        .profile-private-page-library-section-menu li a.selected,
        .profile-private-form-submit-cont,
        .ui-slider-range {
            background-color: var(--igd-panel-2) !important;
            color: var(--igd-text) !important;
        }

        .profile-private-form-line-through-text {
            background-color: var(--igd-bg) !important;
            color: var(--igd-muted) !important;
        }

        /* Grey toggle-button groups (games list / duration / level), sliders */
        .profile-private-form-games-list-btn-cont,
        .profile-private-form-games-list-btn,
        .profile-private-form-duration-btn-inner,
        .profile-private-form-level-btn-inner,
        .profile-private-form-duration-btn-inner a,
        .profile-private-form-level-btn-inner a,
        .settings-galacredit-conversion-btn,
        .ui-slider-handle {
            background-color: #3a3a41 !important;
            color: var(--igd-text) !important;
            border-color: var(--igd-border) !important;
        }

        .profile-private-form-games-list-btn-cont a.selected,
        .profile-private-form-duration-btn-inner a.selected,
        .profile-private-form-level-btn-inner a.selected {
            background-color: var(--igd-accent) !important;
            color: #fff !important;
        }
    `);

    // =====================================================
    // Login / Register / Reset Password (/login)
    // =====================================================

    GM_addStyle(`
        .login-box {
            background-color: var(--igd-panel) !important;
            border: 1px solid var(--igd-border) !important;
        }

        /* Login / Register tabs */
        .login-nav {
            background-color: var(--igd-panel-2) !important;
        }

        .login-nav a {
            background-color: transparent !important;
            color: var(--igd-muted) !important;
        }

        .login-nav a:hover {
            color: var(--igd-text) !important;
        }

        .login-nav a.login-tab-btn-active {
            background-color: var(--igd-panel) !important;
            color: var(--igd-text) !important;
        }

        /* Google's button image has transparent edges; the site's
           white box behind it showed as a white frame
           (login tab: #googleLoginButton, register tab: #googleRegisterButton
           plus a wrapper with the same class) */
        .login-btn-provider-google {
            background-color: transparent !important;
        }

        /* "or" divider */
        .login-form-or span {
            background-color: var(--igd-panel) !important;
            color: var(--igd-muted) !important;
        }

        .login-form-or hr {
            border-color: var(--igd-border) !important;
        }

        /* "Forgot your password?" strip */
        .login-box-footer {
            background-color: var(--igd-panel-2) !important;
        }

        .login-box-footer-inner {
            background-color: transparent !important;
        }

        .login-box-footer-row-2 {
            color: var(--igd-muted) !important;
        }

        .login-box-footer a {
            color: var(--igd-text) !important;
            text-decoration: underline !important;
        }

        .login-box-footer a:hover {
            color: var(--igd-accent) !important;
        }

        /* Error popup */
        .login-form-error-inner {
            background-color: var(--igd-panel) !important;
            border: 1px solid var(--igd-border) !important;
        }

        .login-form-error-confirm a {
            background-color: #3a3a41 !important;
        }
    `);

    // =====================================================
    // Footer (keep only the logo / Discord / download row)
    // =====================================================

    GM_addStyle(`
        footer.default-footer > .top-bar,
        footer.default-footer > .bottom-bar {
            display: none !important;
        }
    `);

    // =====================================================
    // Inputs
    // =====================================================

    GM_addStyle(`
        input, textarea, select, .form-control,
        .newsletter-form .newsletter-form-right input[name="EMAIL"] {
            background-color: var(--igd-panel-2) !important;
            color: var(--igd-text) !important;
            border-color: var(--igd-border) !important;
        }

        input::placeholder, textarea::placeholder {
            color: var(--igd-muted) !important;
        }
    `);

})();

// ————————————————————————————————————————————————————————————
// IndieGala Feudalife (feudalife.indiegala.com)
// ————————————————————————————————————————————————————————————

(function IG_Feudalife() {
    'use strict';

    if (location.hostname !== 'feudalife.indiegala.com') return;

    // =====================================================
    // Palette (same as Dark Theme)
    // =====================================================

    GM_addStyle(`
        :root {
            --igd-bg:      #121214;
            --igd-panel:   #1c1c20;
            --igd-panel-2: #26262b;
            --igd-text:    #e2e2e6;
        }
    `);

    // =====================================================
    // Page Background (light polygon image -> dark)
    // =====================================================

    GM_addStyle(`
        html, body, body.body-bg {
            background-color: var(--igd-bg) !important;
            background-image: none !important;
        }
    `);

    // =====================================================
    // Parchment Frames -> Dark Wood
    // (matches the site's own brown "Go fullscreen" button)
    // =====================================================

    GM_addStyle(`
        .feudalife-game-frame,
        .feudalife-game-frame-footer-box {
            background-color: rgba(42, 26, 12, 0.92) !important;
            border-color: #6b4a22 !important;
            color: #f1e2b1 !important;
        }

        .feudalife-game-frame-footer-box a {
            color: #ffd27a !important;
        }
    `);

    // =====================================================
    // Footer (keep only the logo / Discord / download row)
    // =====================================================

    GM_addStyle(`
        footer.default-footer > .top-bar,
        footer.default-footer > .bottom-bar {
            display: none !important;
        }
    `);

    // =====================================================
    // Shared IndieGala Header Dropdowns
    // =====================================================

    GM_addStyle(`
        .main-submenu-big, .main-submenu-big-left, .main-submenu-big-right-inner,
        nav.main-menu ul li .main-submenu-small,
        nav.secondary-menu ul li .main-submenu-small,
        .header-search .results {
            background-color: var(--igd-panel) !important;
            color: var(--igd-text) !important;
        }

        nav.header-menu ul li ul li, nav.header-menu ul li ul li a,
        .main-submenu-big-left ul li, .main-submenu-big-left ul li a,
        .main-submenu-small a {
            color: var(--igd-text) !important;
        }

        .main-submenu-big-left li a:hover,
        .main-submenu-small a:hover {
            background-color: var(--igd-panel-2) !important;
        }
    `);

})();

// ————————————————————————————————————————————————————————————
// IndieGala Owned Games Overlay (freebies.indiegala.com)
// ————————————————————————————————————————————————————————————

(function IG_OwnedOverlay() {
    'use strict';

    if (window.top !== window.self) return;
    if (location.hostname !== 'freebies.indiegala.com') return;

    const STORAGE_KEY = 'owned_games';

    function getOwnedGames() {
        return GM_getValue(STORAGE_KEY, []);
    }

    function saveOwnedGames(games) {
        GM_setValue(
            STORAGE_KEY,
            [...new Set(games)].sort()
        );
    }

    function getSlug(url) {
        try {
            const u = new URL(url);
            const parts = u.pathname
                .split('/')
                .filter(Boolean);

            return parts[parts.length - 1];
        } catch {
            return null;
        }
    }

    // =====================================================
    // Menu Commands
    // =====================================================

    GM_registerMenuCommand('➕ Add Current Game', () => {

        const slug = getSlug(location.href);

        if (!slug) {
            alert('Could not determine game URL.');
            return;
        }

        const owned = getOwnedGames();

        if (!owned.includes(slug)) {
            owned.push(slug);
            saveOwnedGames(owned);
        }

        alert(`Added:\n${slug}`);

        scanTiles();
    });

    GM_registerMenuCommand('➖ Remove Current Game', () => {

        const slug = getSlug(location.href);

        if (!slug) {
            alert('Could not determine game URL.');
            return;
        }

        const owned = getOwnedGames()
            .filter(game => game !== slug);

        saveOwnedGames(owned);

        alert(`Removed:\n${slug}`);

        location.reload();
    });

    GM_registerMenuCommand('✏️ Add By URL', () => {

        const url = prompt(
            'Paste an IndieGala game URL'
        );

        if (!url)
            return;

        const slug = getSlug(url);

        if (!slug) {
            alert('Invalid URL.');
            return;
        }

        const owned = getOwnedGames();

        if (!owned.includes(slug)) {
            owned.push(slug);
            saveOwnedGames(owned);
        }

        alert(`Added:\n${slug}`);

        scanTiles();
    });

    GM_registerMenuCommand('📋 View Owned Games', () => {

        const owned = getOwnedGames();

        if (!owned.length) {
            alert('No games stored.');
            return;
        }

        alert(
            `Owned Games (${owned.length})\n\n` +
            owned.join('\n')
        );
    });

    GM_registerMenuCommand('💾 Export Owned Games', async () => {

        const data = JSON.stringify(
            getOwnedGames(),
            null,
            2
        );

        try {
            await navigator.clipboard.writeText(data);
            alert('Copied to clipboard.');
        } catch {
            prompt('Copy this:', data);
        }
    });

    GM_registerMenuCommand('📥 Import Owned Games', () => {

        const data = prompt(
            'Paste previously exported JSON'
        );

        if (!data)
            return;

        try {

            const games = JSON.parse(data);

            if (!Array.isArray(games))
                throw new Error();

            saveOwnedGames(games);

            alert(
                `Imported ${games.length} games`
            );

            scanTiles();

        } catch {
            alert('Invalid import data.');
        }
    });

    GM_registerMenuCommand('🗑 Clear Owned Games', () => {

        if (!confirm(
            'Delete the entire owned games list?'
        )) {
            return;
        }

        saveOwnedGames([]);

        alert('Owned list cleared.');

        location.reload();
    });

    GM_registerMenuCommand('⚡ Add Visible Games As Owned', () => {

        const owned = getOwnedGames();

        document
            .querySelectorAll(
                '.products-col-inner a.fit-click[href]'
            )
            .forEach(link => {

                const slug = getSlug(link.href);

                if (
                    slug &&
                    !owned.includes(slug)
                ) {
                    owned.push(slug);
                }
            });

        saveOwnedGames(owned);

        alert(
            `Owned list now contains ${owned.length} games`
        );

        scanTiles();
    });

    // =====================================================
    // Overlay Functions
    // =====================================================

    function addOverlay(tile) {

        if (
            tile.querySelector(
                '.tm-owned-overlay'
            )
        ) {
            return;
        }

        tile.style.position = 'relative';

        // Apply opacity ONLY to existing contents inside tile, excluding the upcoming overlay
        Array.from(tile.children).forEach(child => {
            child.style.opacity = '0.20';
        });

        const overlay =
            document.createElement('div');

        overlay.className =
            'tm-owned-overlay';

        Object.assign(
            overlay.style,
            {
                position: 'absolute',
                inset: '0',
                pointerEvents: 'none',
                zIndex: '9999',
                overflow: 'hidden'
            }
        );

        const ribbon =
            document.createElement('div');

        ribbon.textContent = 'OWNED';

        Object.assign(
            ribbon.style,
            {
                position: 'absolute',
                top: '12px',
                right: '-38px',
                width: '140px',
                padding: '6px 0',
                background: '#28a745',
                color: '#fff',
                fontWeight: 'bold',
                fontSize: '14px',
                textAlign: 'center',
                transform:
                    'rotate(45deg)',
                boxShadow:
                    '0 2px 8px rgba(0,0,0,.5)',
                opacity: '1.0' // Explicitly remains 100% full opacity
            }
        );

        overlay.appendChild(ribbon);

        tile.appendChild(overlay);
    }

    function scanTiles() {

        const owned = getOwnedGames();

        document
            .querySelectorAll(
                '.products-col-inner a.fit-click[href]'
            )
            .forEach(link => {

                const slug =
                    getSlug(link.href);

                if (!slug)
                    return;

                if (
                    !owned.includes(slug)
                ) {
                    return;
                }

                const tile =
                    link.closest(
                        '.products-col-inner'
                    );

                if (
                    tile
                ) {
                    addOverlay(tile);
                }
            });
    }

    // =====================================================
    // Initialization
    // =====================================================

    function init() {

        scanTiles();

        const observer =
            new MutationObserver(
                scanTiles
            );

        observer.observe(
            document.body,
            {
                childList: true,
                subtree: true
            }
        );
    }

    // Script runs at document-start (for the dark theme), so wait for the page
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

})();
