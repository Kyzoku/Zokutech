// ==UserScript==
// @name         SteamGifts: Cleanup & Owned Games
// @version      2026.12.13
// @license      none
// @description  Removes ads, Deals, Discussions, New Bundles and most of the footer, adds a dark mode and hides giveaways for games you own.
// @author       Kryzalin
// @match        https://www.steamgifts.com/*
// @run-at       document-start
// @noframes
// @grant        GM_addStyle
// @grant        GM_getValue
// @grant        GM_setValue
// @grant        GM_registerMenuCommand
// @grant        GM_xmlhttpRequest
// @connect      raw.githubusercontent.com
// @downloadURL  https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/SteamGifts-%20Cleanup%20%26%20Owned%20Games.user.js
// @updateURL    https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/SteamGifts-%20Cleanup%20%26%20Owned%20Games.user.js
// ==/UserScript==

(function () {
    'use strict';

    // =====================================================================
    // Settings
    // =====================================================================
    const DARK = GM_getValue('dark', true);
    const HIDE_OWNED = GM_getValue('hideOwned', true);
    // Owned-games list, uploaded from Playnite (header: Name,Source,GameId).
    const LIST_URL = 'https://raw.githubusercontent.com/Kyzoku/Zokutech/main/Userscripts/SteamGifts/Owned%20Games.csv';
    const LIST_MAX_AGE = 4 * 3600 * 1000;

    const root = document.documentElement;
    if (DARK) root.classList.add('sgk-dark');

    // =====================================================================
    // Styles
    // =====================================================================
    const CLEANUP_CSS = `
    html body .vaglj, html body ins.adsbygoogle, html body [class*="sg_homepage"], html body .bundle_container,
    /* ad wrappers have changing class names: match them by what is inside */
    html body div:has(> .giveaway__row-outer-wrap) > div:not(.giveaway__row-outer-wrap):has(ins, iframe, .bundle_container, a[href*="/redirect?url="] img),
    html body .sidebar > div:has(ins, iframe, .bundle_container, a[href*="/redirect?url="] img),
    html body .pinned-giveaways-header, html body .pinned-giveaways,
    html body .widget-container--margin-top:has(.block_header) { display: none !important; }
    html body .footer_columns, html body .footer_steam { display: none !important; }
    html body footer .footer_lower { border: 0 !important; padding: 8px 0 !important; justify-content: flex-end; }

    .sgk-hidden { display: none !important; }
    html.sgk-show .sgk-hidden { display: block !important; }
    html.sgk-show .sgk-hidden .giveaway__row-inner-wrap, html.sgk-show .featured__container.sgk-hidden { opacity: .45; }
    .sgk-maybe .giveaway__row-inner-wrap { opacity: .55; }
    .sgk-tag { font: 700 10px Arial, sans-serif; padding: 2px 6px; border-radius: 3px; background: #7a5b16; color: #fff; text-shadow: none; }
    .sgk-tag--owned { background: #8a2f3c; }
    #sgk-bar { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; margin: 0 0 10px; font: 700 11px Arial, sans-serif; color: #6b7a8c; }
    #sgk-bar button { font: inherit; cursor: pointer; padding: 5px 10px; border: 1px solid #aeb1b6; border-radius: 4px; background: transparent; color: inherit; }
    #sgk-bar button:hover { border-color: #4b72d4; color: #4b72d4; }
    `;

    const DARK_BASE = `
    html.sgk-dark { color-scheme: dark; background: #17181c; --color-grey-0: #e6e7ea; --color-grey-1: #d0d2d7; --color-grey-2: #b9bcc3;
        --color-grey-3: #a6aab2; --color-grey-4: #8d919a; --color-grey-5: #6c7079; --color-grey-6: #42454d; --color-grey-7: #33353c;
        --color-grey-8: #2b2d33; --color-grey-9: #25272d; }
    html.sgk-dark body { background: #17181c !important; }
    html.sgk-dark header { background: #202228 !important; }
    html.sgk-dark .page__outer-wrap { background: #1c1e23 !important; border-color: #2c2e35 !important; box-shadow: none !important; }
    html.sgk-dark input:not([type="checkbox"]):not([type="radio"]), html.sgk-dark textarea, html.sgk-dark select {
        background-color: #25272d !important; color: #e6e7ea !important; border-color: #42454d !important; }
    html.sgk-dark .nav__absolute-dropdown { background: #25272d !important; border-color: #42454d !important; box-shadow: 0 6px 18px #0008 !important; }
    html.sgk-dark .nav__row { background: transparent !important; border-color: #33353c !important; text-shadow: none !important; }
    html.sgk-dark .nav__row:hover { background: #33353c !important; }
    html.sgk-dark .nav__row__summary__name { color: #e6e7ea !important; }
    html.sgk-dark .nav__row__summary__description { color: #a6aab2 !important; }
    html.sgk-dark option, html.sgk-dark optgroup { background-color: #25272d; color: #e6e7ea; }
    html.sgk-dark .notification--warning { background: #302c1d !important; border-color: #5a5130 !important; color: #d6c98f !important; }
    html.sgk-dark .notification--success { background: #202c1e !important; border-color: #3d5a34 !important; color: #a9cf98 !important; }
    html.sgk-dark .notification a { color: inherit !important; }
    html.sgk-dark #sgk-bar { color: #a6aab2; }
    html.sgk-dark .nav__button-container:not(.nav__button-container--notification),
    html.sgk-dark .nav__button-container:not(.nav__button-container--notification) .nav__button { background: #2b2d33 !important; box-shadow: none !important; color: #d0d2d7 !important; }
    html.sgk-dark .nav__button-container:not(.nav__button-container--notification) .nav__button:hover,
    html.sgk-dark .nav__button-container.is-selected:not(.nav__button-container--notification) .nav__button { background: #3a3d45 !important; color: #fff !important; }
    html.sgk-dark .sidebar__search-container, html.sgk-dark .sidebar__search-input { background: #25272d !important; }
    html.sgk-dark .giveaway__column--contributor-level--negative { background: #3a2427 !important; border-color: #6b3a40 !important; color: #e59aa0 !important; }
    `;

    // Generated from SteamGifts' own stylesheet (light colours mapped to dark).
    const DARK_RULES = `
html.sgk-dark input,html.sgk-dark select,html.sgk-dark textarea{color:#bcc5d5!important}
html.sgk-dark .sidebar__search-container,html.sgk-dark input:not(.sidebar__search-input),html.sgk-dark select,html.sgk-dark textarea{background-color:#202125!important;border-color:#393b41 #393b41 #393b41 #393b41!important}
html.sgk-dark input:focus,html.sgk-dark select:focus,html.sgk-dark textarea:focus{color:#a2adbd!important}
html.sgk-dark .notification--success{background-image:linear-gradient(#232529,#2a2b30)!important;border-color:#4b6732!important;color:#adbc9e!important}
html.sgk-dark .notification--warning{background-image:linear-gradient(#27292d,#292b2f 20px)!important;border-color:#676032!important;color:#bdb79e!important}
html.sgk-dark .chart:nth-of-type(2n){border:1px solid #393b41!important;background-color:#282a2e!important}
html.sgk-dark .chart__subheading__green{color:#b0e5a0!important}
html.sgk-dark .chart__subheading__red{color:#da8f94!important}
html.sgk-dark .chart__tooltip-header{color:#9a9ea9!important}
html.sgk-dark .giveaway__column--birthday{background-image:linear-gradient(#292b2f,#412442)!important;border-color:#663267 #663267 #673267 #663267!important;color:#cc9acc!important}
html.sgk-dark .birthday_event_text{color:#babdc4!important}
html.sgk-dark .birthday_event_btn--dark{background-image:linear-gradient(#27292d,#36383e)!important;border-color:#393b41 #393b41 #393b41 #393b41!important;color:#a9adb6!important}
html.sgk-dark .birthday_event_btn--light{border-color:#393b41!important;color:#a2a6b0!important}
html.sgk-dark .table__column__select{border:1px solid #324167!important}
html.sgk-dark .table__column__select:hover{background-color:#2e3955!important}
html.sgk-dark .tooltip{color:#a6b2cb!important;background-color:#202125!important;background-image:linear-gradient(#202125,#232528)!important}
html.sgk-dark .tooltip_row:not(:last-child){border-bottom:1px dotted #393b41!important}
html.sgk-dark .pagination{box-shadow:none!important;border-top:1px solid #393b41!important;color:#a0a4ae!important}
html.sgk-dark .pagination__navigation a:not(.is-selected){color:#7b98e0!important}
html.sgk-dark .pagination__navigation a:not(.is-selected) span{box-shadow:none!important}
html.sgk-dark .pagination__navigation a.is-selected{color:#e17a9d!important}
html.sgk-dark .popup__keys__heading{color:#7b98e0!important}
html.sgk-dark .popup__keys__description{color:#a0a4ae!important}
html.sgk-dark .popup__keys__list{background-color:#282a2e!important;border:1px solid #393b41!important;color:#a0a4ae!important}
html.sgk-dark .popup__keys__list>div:not(:last-of-type){border-bottom:1px solid #393b41!important}
html.sgk-dark .markdown h1,html.sgk-dark .markdown h2,html.sgk-dark .markdown h3,html.sgk-dark .markdown h4,html.sgk-dark .markdown h5,html.sgk-dark .markdown h6{color:#c4d1e1!important}
html.sgk-dark .markdown table{border:1px solid #393b41!important}
html.sgk-dark .markdown thead{background-color:#282a2e!important;border-bottom:1px solid #393b41!important}
html.sgk-dark .markdown td:not(:last-child),html.sgk-dark .markdown th:not(:last-child){border-right:1px solid #393b41!important}
html.sgk-dark .markdown tr:not(:last-child){border-bottom:1px solid #393b41!important}
html.sgk-dark .markdown pre{background-color:#27282d!important;border:1px solid #393b41!important;color:#a4b2c8!important}
html.sgk-dark .markdown hr{border-top:1px solid #393b41!important;border-bottom:1px solid #393b414c!important}
html.sgk-dark .markdown .spoiler:not(:hover){background-color:#2d2f34!important}
html.sgk-dark .markdown li:before{color:#e17a9d!important}
html.sgk-dark .markdown img{background-color:#202125!important;border:1px solid #393b41!important}
html.sgk-dark .markdown .comment__toggle-attached{color:#d99782!important}
html.sgk-dark .markdown a{color:#7b98e0!important}
html.sgk-dark .markdown blockquote{border-left:5px solid #393b41!important}
html.sgk-dark .markdown .have{border-left-color:#673235!important;background-color:#27292d!important}
html.sgk-dark .markdown .want{border-left-color:#325a67!important;background-color:#27292d!important}
html.sgk-dark .sidebar__entry-insert{border-color:#526732 #4f6732 #4d6732 #4f6732!important;background-image:linear-gradient(#364626,#3a4c29,#40532d)!important;color:#dff6c3f2!important}
html.sgk-dark .sidebar__entry-insert:not(.is-disabled):hover{background-image:linear-gradient(#354525,#3a4c29,#40532d)!important;color:#dff6c3cc!important}
html.sgk-dark .sidebar__entry-insert:not(.is-disabled):active{border-color:#547d2a #4d6732 #5e922a #4f7923!important;background-image:linear-gradient(#3d4f2a,#62982c)!important}
html.sgk-dark .sidebar__entry-delete{border-color:#676732 #676732 #676732 #676732!important;color:#bdb79e!important;background-image:linear-gradient(#26272c,#303237)!important}
html.sgk-dark .sidebar__error{border-color:#393b41 #673247 #673246 #673246!important;color:#c694a7!important;background-image:linear-gradient(#25272b,#2d2f34)!important}
html.sgk-dark .sidebar__suspension{border-color:#393b41 #673247 #673246 #673246!important;color:#c694a7!important;background-image:linear-gradient(#25272b,#2d2f34)!important}
html.sgk-dark .sidebar__entry-loading{color:#a1a4af!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#202125,#2021254d)!important}
html.sgk-dark .sidebar__entry-loading:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125,#2021258c)!important}
html.sgk-dark .sidebar__entry-loading:not(.is-disabled):active{box-shadow:none!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .sidebar__suspension-time{border:1px solid #393b41!important;background-image:linear-gradient(#20212580,#2021250d)!important;color:#a0a4ae!important}
html.sgk-dark .sidebar__action-button{border-color:#526732 #4f6732 #4d6732 #4f6732!important;background-image:linear-gradient(#364626,#3a4c29,#40532d)!important;color:#dff6c3f2!important}
html.sgk-dark .sidebar__action-button:not(.is-disabled):hover{background-image:linear-gradient(#354525,#3a4c29,#40532d)!important;color:#dff6c3cc!important}
html.sgk-dark .sidebar__action-button:not(.is-disabled):active{border-color:#547d2a #4d6732 #5e922a #4f7923!important;background-image:linear-gradient(#3d4f2a,#62982c)!important}
html.sgk-dark .sidebar__heading{border-bottom:1px solid #393b41!important;box-shadow:none!important;color:#a0a4ae!important}
html.sgk-dark .sidebar__navigation__item__link:hover{background-image:linear-gradient(#202125,#20212566)!important;border:1px solid #393b41!important}
html.sgk-dark .sidebar__navigation__item__link:not(:hover) .sidebar__navigation__item__underline{border-bottom:1px dotted #393b41!important;box-shadow:none!important}
html.sgk-dark .sidebar__navigation__item__count{color:#a0a4ae!important}
html.sgk-dark .sidebar__navigation__item__name,html.sgk-dark .sidebar__navigation__item:not(.is-selected) i{color:#7b98e0!important}
html.sgk-dark .sidebar__navigation__item.is-selected .sidebar__navigation__item__name,html.sgk-dark .sidebar__navigation__item.is-selected i{color:#e17a9d!important}
html.sgk-dark .table__column__key__redeem{background-image:linear-gradient(#232529,#2a2b30)!important;border:1px solid #4b6732!important;color:#adbc9e!important}
html.sgk-dark .table--summary,html.sgk-dark .table__heading{border:1px solid #393b41!important;background-color:#282a2e!important}
html.sgk-dark .table__heading{color:#a0a4ae!important}
html.sgk-dark .table__column__description--indent{border-left:1px dotted #393b41!important;box-shadow:none!important}
html.sgk-dark .table__column__heading{color:#c4d1e1!important}
html.sgk-dark .table__column__secondary-link{color:#7b98e0!important;box-shadow:none!important}
html.sgk-dark .row-spacer{background-color:#2f323766!important;border-left:1px solid #393b41!important;border-right:1px solid #393b41!important}
html.sgk-dark .table__row-outer-wrap{color:#a0a4ae!important}
html.sgk-dark .table__row-outer-wrap:not(:last-of-type){border-bottom:1px solid #393b41!important;box-shadow:none!important}
html.sgk-dark .poll__vote-button{color:#a1a4af!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#202125,#2021254d)!important}
html.sgk-dark .poll__vote-button:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125,#2021258c)!important}
html.sgk-dark .poll__vote-button:not(.is-disabled):active{box-shadow:none!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .poll__answer-container .poll__vote-graph{border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#33353b,#393b41)!important}
html.sgk-dark .poll__answer-container.is-selected .poll__vote-graph{border-color:#526732 #4f6732 #4f6732 #526732!important;background-image:linear-gradient(#364626,#3a4c29)!important}
html.sgk-dark .poll__vote-results__total{color:#c4d1e1!important}
html.sgk-dark .poll__vote-results__percentage{color:#a0a4ae!important}
html.sgk-dark .popup{background-color:#25272b!important}
html.sgk-dark .popup img{background-color:#202125!important}
html.sgk-dark .popup__icon{color:#c4d1e1!important}
html.sgk-dark .popup__heading{color:#a9adb6!important}
html.sgk-dark .popup__description{color:#a0a4ae!important}
html.sgk-dark .popup__description__small{color:#a0a4ae!important}
html.sgk-dark .popup__description__small a{box-shadow:none!important}
html.sgk-dark .popup__description__large{color:#9b9faa!important}
html.sgk-dark .popup__actions{color:#a0a4ae!important}
html.sgk-dark .popup__actions>*{box-shadow:none!important}
html.sgk-dark .popup__btn{border-top-color:#393b41!important;border-right-color:#393b41!important;border-bottom-color:#393b41!important;border-left-color:#393b41!important;color:#7b98e0!important}
html.sgk-dark .popup__btn.red{background-image:linear-gradient(#24262a,#422323)!important;border-color:#673232!important;color:#f2a3a3!important}
html.sgk-dark .offer__outer-wrap{background-image:linear-gradient(#32353a,#2e3035 7px,#2d2f34 15px,#34363c)!important}
html.sgk-dark .offer__about__h1{color:#9da7be!important}
html.sgk-dark .offer{background-image:linear-gradient(#222327,#2e3035)!important}
html.sgk-dark .offer:hover{background-image:linear-gradient(#2a394d,#2b394f)!important;box-shadow:none!important;border-left-color:#324567!important}
html.sgk-dark .offer__name,html.sgk-dark .offer__list-price{color:#9296a2!important}
html.sgk-dark .offer__sale-price{color:#a4b2cd!important}
html.sgk-dark .offer__discount{background-image:linear-gradient(#364626,#3a4c29,#40532d)!important;border-color:#526732 #4f6732 #4d6732 #4f6732!important;color:#dff6c3f2!important}
html.sgk-dark .offer:not(:last-child){border-right:1px solid #3a475f33!important}
html.sgk-dark .offer:not(:first-child){border-left:1px solid #393b4159!important}
html.sgk-dark .ui-datepicker{background-color:#202125!important;color:#a0a4ae!important}
html.sgk-dark .ui-datepicker table{border-left:1px solid #393b41!important;border-right:1px solid #393b41!important}
html.sgk-dark .ui-datepicker-header{background-image:linear-gradient(#2b3650,#2d3853)!important}
html.sgk-dark .ui-datepicker-next span,html.sgk-dark .ui-datepicker-prev span{border-bottom:1px dotted #393b4166!important}
html.sgk-dark .ui-datepicker thead{background-color:#282a2e!important;border-bottom:1px solid #393b41!important}
html.sgk-dark .ui-datepicker tbody td:not(:last-child){border-right:1px solid #393b41!important}
html.sgk-dark .ui-datepicker tbody tr{border-bottom:1px solid #393b41!important}
html.sgk-dark .ui-datepicker td:not(.datepicker-highlight-range) .ui-state-highlight:not(.ui-state-active){color:#e17a9d!important}
html.sgk-dark .ui-datepicker td:not(.datepicker-highlight-range) a:not(.ui-state-active):hover{color:#7b98df!important}
html.sgk-dark .ui-datepicker-calendar td:not(.datepicker-highlight-range) .ui-state-default:not(.ui-state-active){background-image:linear-gradient(#202125,#26272b)!important;box-shadow:none!important}
html.sgk-dark .ui-datepicker-calendar .ui-state-hover{background:#202125!important}
html.sgk-dark .ui-datepicker-calendar .ui-state-active,html.sgk-dark .ui-datepicker-calendar td.datepicker-highlight-range a{background-color:#21283e!important;color:#7b98e0!important}
html.sgk-dark .ui-slider-horizontal{border:1px solid #393b41!important;background-color:#202125!important}
html.sgk-dark .ui-timepicker-div{background-color:#24262a!important;border-left:1px solid #393b41!important;border-right:1px solid #393b41!important;border-bottom:1px solid #323f67!important}
html.sgk-dark .ui-slider-horizontal .ui-slider-handle{background-image:linear-gradient(#2b3650,#2d3853)!important}
html.sgk-dark .ui-datepicker-buttonpane{border-bottom:1px solid #323f67!important;border-left:1px solid #323f67!important;border-right:1px solid #323f67!important}
html.sgk-dark .ui-datepicker-buttonpane button{background-image:linear-gradient(#26282c,#21283d)!important;color:#7b98e0!important;border-left:1px solid #393b4159!important;border-top:1px solid #393b4159!important}
html.sgk-dark .ui-datepicker-buttonpane button:not(:last-child){border-right:1px solid #323f67!important}
html.sgk-dark .ui-datepicker-buttonpane button:hover{background-image:linear-gradient(#222327,#21283d)!important}
html.sgk-dark .ui-slider .ui-slider-range{background-image:linear-gradient(#26282c,#21283d)!important}
html.sgk-dark .comment__envelope{background-color:#202125!important;border-color:#393b41!important;color:#9397a3!important}
html.sgk-dark .page__outer-wrap{color:#bcc5d5!important;background-color:#25272b!important}
html.sgk-dark .widget-container>div:not(:first-child){border-left:1px solid #393b41!important;box-shadow:none!important}
html.sgk-dark .page__heading>*{background-image:linear-gradient(#202125,#20212566)!important;border:1px solid #393b41!important;color:#7b98e0!important}
html.sgk-dark .page__heading__breadcrumbs i{color:#a0a4ae!important}
html.sgk-dark .page__heading__button--red,html.sgk-dark .giveaway__column--contributor-level--negative{border-color:#393b41 #673233 #673332 #673233!important;color:#c89b9bf2!important;background-image:linear-gradient(#27282c,#2d2f34)!important}
html.sgk-dark .page__heading__button--green,html.sgk-dark .giveaway__column--contributor-level--positive{border-color:#393b41 #4c6732 #4d6633 #4c6732!important;color:#bcd4a3!important;background-image:linear-gradient(#26282c,#2e3034)!important}
html.sgk-dark .page__heading__button.is-selected{background-image:linear-gradient(#31333940,#31333973)!important;border-color:#393b41 #393b41 #393b41 #393b41!important;box-shadow:none!important;color:#9095a1!important}
html.sgk-dark .page__heading__absolute-dropdown{border:1px solid #393b41!important}
html.sgk-dark .page__heading__row{background-image:linear-gradient(#202125,#232528)!important}
html.sgk-dark .page__heading__row:not(:first-child){border-top:1px dashed #393b41!important}
html.sgk-dark .page__heading__row:hover{background-image:linear-gradient(#2a394e 0% 100%)!important}
html.sgk-dark .page__heading__row__name{color:#7b98e0!important}
html.sgk-dark .comments__entity{background-color:#282a2e!important;border:1px solid #393b41!important;color:#a0a4ae!important}
html.sgk-dark .comment__submit-button,html.sgk-dark .page__description__save{color:#a1a4af!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#202125,#2021254d)!important}
html.sgk-dark .comment__submit-button:not(.is-disabled):hover,html.sgk-dark .page__description__save:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125,#2021258c)!important}
html.sgk-dark .comment__submit-button:not(.is-disabled):active,html.sgk-dark .page__description__save:not(.is-disabled):active{box-shadow:none!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .comment__cancel-button span,html.sgk-dark .page__description__cancel span,html.sgk-dark .form__edit-button span,html.sgk-dark .form__logout-button span{box-shadow:none!important}
html.sgk-dark .comments>.comment:not(:last-child){border-bottom:1px solid #393b41!important;box-shadow:none!important}
html.sgk-dark .comment__child{box-shadow:none!important;background-color:#20212533!important;border:1px solid #393b41!important}
html.sgk-dark .comment__author i.is_permalink{color:#b0d789!important}
html.sgk-dark .comment__children:not(.comment__children--no-indent){border-left:1px solid #393b41!important;box-shadow:none!important}
html.sgk-dark .comment__username--deleted{color:#a0a4ae!important}
html.sgk-dark .comment__username:not(.comment__username--op) a{color:#7b98e0!important;box-shadow:none!important}
html.sgk-dark .comment__username--op{background-color:#2d3853!important}
html.sgk-dark .comment__role-name{color:#a0a4ae!important}
html.sgk-dark .comment__delete-state .comment__description{color:#a0a4ae!important}
html.sgk-dark .comment__cancel-button,html.sgk-dark .page__description__cancel,html.sgk-dark .form__edit-button,html.sgk-dark .form__logout-button{color:#a0a4ae!important}
html.sgk-dark .comment__actions{color:#9397a3!important}
html.sgk-dark .comment__actions__button{box-shadow:none!important}
html.sgk-dark .form__heading__number,html.sgk-dark .form__heading__optional{color:#a0a4ae!important}
html.sgk-dark .form__heading__text{color:#7b98e0!important}
html.sgk-dark .form__row__indent{border-left:1px solid #393b41!important;box-shadow:none!important}
html.sgk-dark .form__checkbox{color:#a0a4ae!important}
html.sgk-dark .form__checkbox:not(:last-of-type){border-bottom:1px dotted #393b41!important}
html.sgk-dark .form__checkbox.is-selected{color:#7b98e0!important}
html.sgk-dark .form__add-answer-button{color:#a1a4af!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#202125,#2021254d)!important}
html.sgk-dark .form__add-answer-button:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125,#2021258c)!important}
html.sgk-dark .form__add-answer-button:not(.is-disabled):active{box-shadow:none!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .form__saving-button{color:#a1a4af!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#202125,#2021254d)!important}
html.sgk-dark .form__saving-button:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125,#2021258c)!important}
html.sgk-dark .form__saving-button:not(.is-disabled):active{box-shadow:none!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .form__submit-button{border-color:#526732 #4f6732 #4d6732 #4f6732!important;background-image:linear-gradient(#364626,#3a4c29,#40532d)!important;color:#dff6c3f2!important}
html.sgk-dark .form__submit-button:not(.is-disabled):hover{background-image:linear-gradient(#354525,#3a4c29,#40532d)!important;color:#dff6c3cc!important}
html.sgk-dark .form__submit-button:not(.is-disabled):active{border-color:#547d2a #4d6732 #5e922a #4f7923!important;background-image:linear-gradient(#3d4f2a,#62982c)!important}
html.sgk-dark .form__sync-default{border-color:#526732 #4f6732 #4d6732 #4f6732!important;background-image:linear-gradient(#364626,#3a4c29,#40532d)!important;color:#dff6c3f2!important}
html.sgk-dark .form__sync-default:not(.is-disabled):hover{background-image:linear-gradient(#354525,#3a4c29,#40532d)!important;color:#dff6c3cc!important}
html.sgk-dark .form__sync-default:not(.is-disabled):active{border-color:#547d2a #4d6732 #5e922a #4f7923!important;background-image:linear-gradient(#3d4f2a,#62982c)!important}
html.sgk-dark .form__sync-loading{color:#a1a4af!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#202125,#2021254d)!important}
html.sgk-dark .form__sync-loading:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125,#2021258c)!important}
html.sgk-dark .form__sync-loading:not(.is-disabled):active{box-shadow:none!important;border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .form__input-description{color:#a0a4ae!important}
html.sgk-dark .form_list{background-color:#282a2e!important;border:1px solid #393b41!important}
html.sgk-dark .form_list_item:not(:last-child){border-bottom:1px solid #393b41!important}
html.sgk-dark .form_list_item.is-selected{background-image:linear-gradient(#222327,#24262a 25px)!important;box-shadow:none!important}
html.sgk-dark .form_list_item_check{color:#7b98e0!important}
html.sgk-dark .form_list_item_summary_name{color:#c4d1e1!important}
html.sgk-dark .form_list_item_summary_users{color:#a0a4ae!important}
html.sgk-dark .form_list_navigation span{color:#9397a3!important}
html.sgk-dark .form__level{color:#7b98e0!important}
html.sgk-dark .sidebar__shortcut-inner-wrap>*{border:1px solid #393b41!important;background-image:linear-gradient(#20212580,#2021250d)!important}
html.sgk-dark .sidebar__shortcut-tooltip-absolute{background-image:linear-gradient(#27292d,#292b2f 20px)!important;border:1px solid #676032!important;color:#bdb79e!important}
html.sgk-dark .sidebar__shortcut-inner-wrap>*:not(.is-disabled):hover{color:#9ea2ac!important;background-image:linear-gradient(#202125e6,#2021250d)!important}
html.sgk-dark .sidebar__shortcut-inner-wrap>*:not(.is-disabled):active{border-color:#393b41 #393b41 #393b41 #393b41!important;background-image:linear-gradient(#31333940,#31333973)!important;color:#9095a1!important}
html.sgk-dark .sidebar__shortcut-inner-wrap>*.is-selected.sidebar__shortcut__whitelist,html.sgk-dark .page__heading__button--blue{border-color:#324267 #324167 #324267 #324167!important;background-image:linear-gradient(#292b2f,#242e42)!important;color:#9aa8cc!important}
html.sgk-dark .sidebar__shortcut-inner-wrap>*.is-selected.sidebar__shortcut__blacklist,html.sgk-dark .sidebar__shortcut-inner-wrap>*.is-selected.sidebar__shortcut__filter{border-color:#673243 #673244 #673244 #673245!important;background-image:linear-gradient(#292b2f,#42242f)!important;color:#cc9aaa!important}
html.sgk-dark .homepage_table_column_heading{color:#c4d1e1!important}
html.sgk-dark .giveaway_image_thumbnail_missing,html.sgk-dark .table_image_thumbnail_missing,html.sgk-dark .table_image_avatar_missing,html.sgk-dark .table_image_flag_missing{background-color:#202125!important;border:1px solid #393b41!important}
html.sgk-dark .view_key_btn{background-image:linear-gradient(#202125,#282a2e)!important;border:1px solid #393b41!important}
html.sgk-dark .view_key_btn:not(.is_loading){color:#7b98e0!important}
html.sgk-dark .icon_to_clipboard{color:#7b98e0!important}
html.sgk-dark .page__description__edit{color:#9397a3!important;box-shadow:none!important}
html.sgk-dark .pinned-giveaways-tab{background-color:#27282d!important;color:#a0a4ae!important;border:1px solid #393b41!important}
html.sgk-dark .pinned-giveaways-expand{color:#7b98e0!important}
html.sgk-dark .pinned-giveaways{border:1px solid #393b41!important;background-color:#27282d!important}
html.sgk-dark .giveaway__row-outer-wrap:not(:last-child){border-bottom:1px solid #393b41!important;box-shadow:none!important}
html.sgk-dark .giveaway__heading__name{color:#c4d1e1!important}
html.sgk-dark .giveaway__heading__name__promotion{color:#bad79d!important}
html.sgk-dark .giveaway__heading__thin{color:#a0a4ae!important}
html.sgk-dark .giveaway__columns>*{color:#a0a4ae!important;background-image:linear-gradient(#20212599,#20212559 6px,#2021251a)!important;border:1px solid #393b41!important}
html.sgk-dark .giveaway__columns>*:not(.giveaway__column--group):not(.giveaway__column--whitelist):not(.giveaway__column--invite-only):not(.giveaway__column--community-voted):not(.giveaway__column--region-restricted):not(.giveaway__column--contributor-level){box-shadow:none!important}
html.sgk-dark .giveaway__column--group{background-image:linear-gradient(#364626,#3a4c29,#40532d)!important;border-color:#526732 #4f6732 #4d6732 #4f6732!important;color:#dff6c3f2!important}
html.sgk-dark .giveaway__column--whitelist{background-image:linear-gradient(#292b2f,#242e42)!important;border-color:#324267 #324167 #324267 #324167!important;color:#9aa8cc!important}
html.sgk-dark .giveaway__column--invite-only,html.sgk-dark .giveaway__column--community-voted,html.sgk-dark .giveaway__column--region-restricted{background-image:linear-gradient(#27292d,#2f3136)!important;border-color:#393b41 #393b41 #393b41 #393b41!important;color:#9ea2ac!important}
html.sgk-dark .giveaway__username{color:#7b98e0!important;box-shadow:none!important}
html.sgk-dark .giveaway__links i{color:#7b98e0!important}
html.sgk-dark .giveaway__links span{color:#7b98e0!important;box-shadow:none!important}
html.sgk-dark .giveaway__quick-entry-wrap{border:1px solid #393b41!important}
html.sgk-dark .giveaway__quick-entry-form,html.sgk-dark .giveaway__quick-entry-btn--description{background-image:linear-gradient(#202125,#27282d)!important}
html.sgk-dark .giveaway__quick-entry-btn--description,html.sgk-dark .giveaway__quick-entry-loading{color:#a0a4ae!important}
html.sgk-dark .giveaway__quick-entry-btn--description:hover{background-image:linear-gradient(#232528,#25272b)!important;color:#7b98e0!important}
html.sgk-dark .giveaway__row-inner-wrap.has-description .giveaway__quick-entry-btn--insert,html.sgk-dark .giveaway__row-inner-wrap.has-description .giveaway__quick-entry-btn--delete,html.sgk-dark .giveaway__row-inner-wrap.has-description .giveaway__quick-entry-loading{border-left:1px solid #393b41!important}
html.sgk-dark .giveaway__quick-entry-error{border-right:1px solid #393b41!important}
html.sgk-dark .giveaway__quick-entry-btn--insert:hover:not(.is-locked){background-image:linear-gradient(#25272b,#2b2d31)!important}
html.sgk-dark .giveaway__quick-entry-btn--delete:hover{background-image:linear-gradient(#232528,#292a2f)!important}
html.sgk-dark .giveaway__quick-entry-btn--description.is-active{background-image:linear-gradient(#232528,#25272b)!important;color:#7b98e0!important}
html.sgk-dark .giveaway__description-panel{border:1px solid #393b41!important;background-color:#27282d!important}
html.sgk-dark .global__image-outer-wrap{background-color:#202125!important;border:1px solid #393b41!important}
html.sgk-dark .cp-color-picker{border:1px solid #393b41!important;background-color:#202125!important;background-image:linear-gradient(#202125,#232528)!important}
html.sgk-dark .patreon_hero{background-color:#2a2c31!important}
html.sgk-dark .patreon_hero_step:not(:last-child){border-right:1px solid #393b41!important}
html.sgk-dark .patreon_hero_step_description{color:#b0bdd0!important}
html.sgk-dark .patreon_hero_step:nth-child(1) .patreon_hero_step_number{color:#ed9a84!important}
html.sgk-dark .patreon_hero_step:nth-child(2) .patreon_hero_step_number{color:#91caef!important}
html.sgk-dark .patreon_hero_step:nth-child(3) .patreon_hero_step_number{color:#a6f2c4!important}
html.sgk-dark .patreon_hero_step_action_btn.is_loading{background-color:#373a40!important;border-color:#393b41!important}
html.sgk-dark .patreon_hero_step:nth-child(2) .patreon_hero_step_action_outline{border-color:#325267!important;color:#99cdf0!important}
html.sgk-dark .patreon_hero_step:nth-child(3) .patreon_hero_step_action_outline{border-color:#376248!important;color:#a6f2c4!important}
html.sgk-dark .patreon_reward:not(:last-child){border-bottom:1px dotted #393b41!important}
html.sgk-dark .patreon_reward.is_locked .patreon_reward_icon{border:1px dashed #393b41!important}
html.sgk-dark .patreon_reward:not(.is_locked) .patreon_reward_icon{border:1px solid #336648!important;background-image:linear-gradient(#202125,#282a2e)!important}
html.sgk-dark .patreon_reward.is_locked .patreon_reward_icon i{color:#a0a4ae!important}
html.sgk-dark .patreon_reward:not(.is_locked) .patreon_reward_icon i{color:#a6f2c4!important}
html.sgk-dark .patreon_reward.is_locked .patreon_reward_summary_name{color:#a0a4ae!important}
html.sgk-dark .patreon_reward:not(.is_locked) .patreon_reward_summary_name{color:#7b98e0!important}
html.sgk-dark .patreon_reward_summary_description{color:#a0a4ae!important}
html.sgk-dark .patreon_reward_summary_checkbox_inner{background-image:linear-gradient(#20212526,#20212500)!important}
html.sgk-dark .patreon_reward_summary_color_image_outer,html.sgk-dark .patreon_reward_summary_checkbox_outer{background-color:#202125!important;border:1px solid #393b41!important}
html.sgk-dark .patreon_reward_summary_color_image_inner,html.sgk-dark .patreon_reward_summary_checkbox_inner{background-color:#383a40!important}
html.sgk-dark .patreon_reward_summary_color:not(.is_inactive) .patreon_reward_summary_color_image_inner{background-image:linear-gradient(#20212526,#20212500)!important}
html.sgk-dark .patreon_reward_summary_color.is_inactive .patreon_reward_summary_color_image_inner{background-image:repeating-linear-gradient(45deg,transparent,transparent 5px,#202125 5px,#202125 10px)!important}
html.sgk-dark .patreon_reward_summary_color_name,html.sgk-dark .patreon_reward_summary_checkbox{color:#a5a9b3!important}
html.sgk-dark .patreon_reward_summary_color_cancel{color:#9397a3!important}
html.sgk-dark .patreon_reward_avatar>div:not(:last-child){border-right:1px dotted #393b41!important}
html.sgk-dark .patreon_reward_avatar_slider_name{color:#a5a9b3!important}
html.sgk-dark .patreon_reward_avatar_style_solid{border-top:2px solid #393b41!important}
html.sgk-dark .patreon_reward_avatar_style_dashed{border-top:2px dashed #393b41!important}
html.sgk-dark .patreon_reward_avatar_style_double{border-top:4px double #393b41!important}
html.sgk-dark .patreon_reward_avatar_style_dotted{border-top:2px dotted #393b41!important}
html.sgk-dark .patreon_reward_avatar_preview{border:1px solid #393b41!important;background-color:#202125!important}
html.sgk-dark .patreon_reward_gif>div:last-child{border-left:1px dotted #393b41!important}
html.sgk-dark .patreon_reward_gif_heading{border-bottom:1px dotted #393b41!important;color:#a5a9b3!important}
html.sgk-dark .patreon_reward_gif_divider{border-bottom:1px dotted #393b41!important}
html.sgk-dark .patreon_reward_gif_option.is_loading>div{background-color:#383a40f2!important}
html.sgk-dark .user-notifications{border:1px solid #393b41!important;background:#232528!important}
html.sgk-dark .user-notification:not(:last-child){border-bottom:1px solid #393b41!important}
html.sgk-dark .user-notification-icon{color:#7b98e0!important}
html.sgk-dark .user-notification-name{color:#c4d1e1!important}
html.sgk-dark .user-notification-description{color:#a0a4ae!important}
html.sgk-dark .user-notification-link{border:1px solid #324167!important;color:#7b98e0!important}
html.sgk-dark .user-notification-link:hover{background:#2e3955!important}
html.sgk-dark .user-notification-dismiss{color:#9eacbd!important}
    `;

    GM_addStyle(CLEANUP_CSS + (DARK ? DARK_BASE + DARK_RULES : ''));

    // =====================================================================
    // Name matching
    // =====================================================================
    const norm = s => String(s).normalize('NFKD').replace(/[̀-ͯ]/g, '')
        .replace(/[™®©℠]/g, '').toLowerCase().replace(/&/g, 'and').replace(/[^\p{L}\p{N}]/gu, '');
    const EDITION = /\s*[-–—:]?\s*\(?\b(game of the year|goty|deluxe|digital deluxe|definitive|complete|enhanced|ultimate|gold|special|collector['’]?s|anniversary|remastered)(\s+edition)?\)?\s*$/i;
    const base = s => norm(String(s).replace(EDITION, ''));

    // Reads a plain list (one name per line) or a CSV with a "Name" column.
    function splitCsv(text) {
        const first = text.split(/\r?\n/, 1)[0];
        const sep = (first.match(/;/g) || []).length > (first.match(/,/g) || []).length ? ';' : ',';
        const rows = [];
        let row = [], cell = '', quoted = false;
        for (let i = 0; i < text.length; i++) {
            const c = text[i];
            if (quoted) {
                if (c === '"' && text[i + 1] === '"') { cell += '"'; i++; }
                else if (c === '"') quoted = false;
                else cell += c;
            } else if (c === '"' && !cell) quoted = true;
            else if (c === sep) { row.push(cell); cell = ''; }
            else if (c === '\n') { row.push(cell.replace(/\r$/, '')); rows.push(row); row = []; cell = ''; }
            else cell += c;
        }
        if (cell || row.length) { row.push(cell.replace(/\r$/, '')); rows.push(row); }
        return rows;
    }

    function parseList(text) {
        text = text.replace(/^﻿/, '');
        const lines = text.split(/\r?\n/);
        const header = splitCsv(lines[0] || '')[0] || [];
        const cols = header.map(h => h.trim().toLowerCase().replace(/\s/g, ''));
        const nameCol = cols.indexOf('name');
        if (nameCol < 0) return { names: lines.map(l => l.trim()).filter(Boolean), apps: [] };
        const srcCol = cols.indexOf('source'), idCol = cols.indexOf('gameid');
        const names = [], apps = [];
        for (const r of splitCsv(text).slice(1)) {
            const name = (r[nameCol] || '').trim();
            if (name) names.push(name);
            if (srcCol >= 0 && idCol >= 0 && /^steam$/i.test((r[srcCol] || '').trim()) && /^\d+$/.test(r[idCol] || '')) apps.push(+r[idCol]);
        }
        return { names, apps };
    }

    // =====================================================================
    // Owned data
    // =====================================================================
    // Steam ownership is left to the site's own "Hide games you already own" setting.
    let apps, names, bases;
    function loadOwned() {
        const list = GM_getValue('playnite', { names: [], apps: [] });
        apps = new Set(list.apps);
        names = new Set(list.names.map(norm).filter(Boolean));
        bases = new Set(list.names.map(base).filter(Boolean));
    }

    // 'owned' (hide), 'maybe' (dim) or ''
    function check(storeUrl, title, slug) {
        const m = /\/app\/(\d+)/.exec(storeUrl || '');
        if (m && apps.has(+m[1])) return 'owned';
        const cut = /(\.\.\.|…)$/.test(title);      // long titles are shortened: use the address instead
        const full = cut ? slug : title;
        if (!full) return '';
        if (names.has(norm(full))) return 'owned';
        return bases.has(base(cut ? full.replace(/-/g, ' ') : full)) ? 'maybe' : '';
    }

    // Loads the list from GitHub. Any failure keeps the saved copy.
    // done(error, count) is only used by the menu command.
    function refreshList(force, done = () => {}) {
        if (!force && Date.now() - GM_getValue('listChecked', 0) < LIST_MAX_AGE) return;
        GM_setValue('listChecked', Date.now());
        GM_xmlhttpRequest({
            method: 'GET',
            url: LIST_URL,
            timeout: 20000,
            onload: res => {
                if (res.status !== 200) return done(res.status === 404 ? 'file not found (404). Set up the upload in Playnite first.' : `GitHub answered ${res.status}.`);
                const text = (res.responseText || '').replace(/^\uFEFF/, '');
                if (!/^"?name"?\s*[,;]/i.test(text)) return done('the file does not start with a "Name" column.');
                const list = parseList(text);
                if (!list.names.length) return done('the file has no games in it.');
                GM_setValue('playnite', list);
                loadOwned();
                apply();
                done(null, list.names.length);
            },
            onerror: () => done('could not reach GitHub.'),
            ontimeout: () => done('GitHub took too long to answer.')
        });
    }

    const slugOf = a => (/\/giveaway\/[^/]+\/([^/?#]+)/.exec((a && a.getAttribute('href')) || '') || [])[1] || '';

    // =====================================================================
    // Page
    // =====================================================================
    const LIST_PAGE = /^\/($|giveaways(\/|$)|game\/|group\/)/.test(location.pathname);

    function tag(parent, state) {
        const t = document.createElement('span');
        t.className = 'sgk-tag' + (state === 'owned' ? ' sgk-tag--owned' : '');
        t.textContent = state === 'owned' ? 'Owned' : 'Possibly owned';
        parent.appendChild(t);
    }

    function apply() {
        if (!document.body) return;
        document.querySelectorAll('.sgk-tag').forEach(e => e.remove());
        let hidden = 0;
        for (const row of document.querySelectorAll('.giveaway__row-outer-wrap')) {
            if (row.closest('.pinned-giveaways')) continue;   // Featured block is removed
            const link = row.querySelector('a.giveaway__heading__name');
            if (!link) continue;
            const store = row.querySelector('a.giveaway__icon[href*="store.steampowered.com"]');
            const state = check(store && store.href, link.textContent.trim(), slugOf(link));
            const hide = state === 'owned' && HIDE_OWNED && LIST_PAGE;
            row.classList.toggle('sgk-hidden', hide);
            row.classList.toggle('sgk-maybe', state === 'maybe');
            if (hide) hidden++;
            if (state) tag(link.parentElement, state);
        }
        // The large header giveaway on list pages (single giveaway pages keep theirs).
        const head = LIST_PAGE && document.querySelector('.featured__container');
        if (head) {
            const hl = head.querySelector('.featured__heading__medium a');
            const state = hl ? check('', hl.textContent.trim(), slugOf(hl)) : '';
            const hide = state === 'owned' && HIDE_OWNED;
            head.classList.toggle('sgk-hidden', hide);
            if (hide) hidden++;
            if (state && !hide) tag(hl.parentElement, state);
        }
        // A single giveaway page is never hidden, only labelled.
        if (location.pathname.startsWith('/giveaway/')) {
            const title = document.querySelector('.featured__heading__medium');
            const store = document.querySelector('.featured__heading a[href*="store.steampowered.com"]');
            const state = title && check(store && store.href, title.textContent.trim(), '');
            if (state) tag(title.parentElement, state);
        }
        bar(hidden);
    }

    function importList() {
        const input = document.createElement('input');
        input.type = 'file';
        input.accept = '.csv,.txt';
        input.onchange = async () => {
            if (!input.files[0]) return;
            const list = parseList(await input.files[0].text());
            if (!list.names.length) return alert('No game names found in that file.');
            GM_setValue('playnite', list);
            loadOwned();
            apply();
            alert(`Imported ${list.names.length} games.\nThe next successful refresh from GitHub replaces this list.`);
        };
        input.click();
    }

    function bar(hidden) {
        const heading = document.querySelector('.page__heading');
        if (!LIST_PAGE || !heading) return;
        let el = document.getElementById('sgk-bar');
        if (!el) {
            el = document.createElement('div');
            el.id = 'sgk-bar';
            heading.parentElement.insertBefore(el, heading);
        }
        el.textContent = '';
        const text = s => el.appendChild(Object.assign(document.createElement('span'), { textContent: s }));
        const button = (label, fn) => el.appendChild(Object.assign(document.createElement('button'), { type: 'button', textContent: label, onclick: fn }));
        text(`${hidden} owned hidden`);
        if (hidden) button(root.classList.contains('sgk-show') ? 'Hide them' : 'Show them', () => { root.classList.toggle('sgk-show'); apply(); });
        const count = GM_getValue('playnite', { names: [] }).names.length;
        button(count ? `Owned list: ${count} (import file)` : 'Import Playnite list', importList)
            .title = 'Loaded from GitHub automatically. A file imported here is replaced at the next refresh.';
    }

    // =====================================================================
    // Menu and start
    // =====================================================================
    const toggle = (key, value, label) => GM_registerMenuCommand(`${label}: ${value ? 'ON (click to turn off)' : 'OFF (click to turn on)'}`,
        () => { GM_setValue(key, !value); location.reload(); });
    toggle('dark', DARK, 'Dark mode');
    toggle('hideOwned', HIDE_OWNED, 'Hide owned games');
    GM_registerMenuCommand('Refresh owned list now', () => refreshList(true, (error, count) =>
        alert(error ? `Owned list not refreshed: ${error}\nThe saved copy is kept.` : `Owned list refreshed: ${count} games.`)));
    GM_registerMenuCommand('Import Playnite list (until next refresh)', importList);

    function start() {
        loadOwned();
        apply();            // saved copy first
        refreshList(false);
        let queued = false;
        new MutationObserver(muts => {
            const added = muts.some(m => [...m.addedNodes].some(n => n.nodeType === 1 &&
                (n.matches('.giveaway__row-outer-wrap') || n.querySelector('.giveaway__row-outer-wrap'))));
            if (!added || queued) return;
            queued = true;
            requestAnimationFrame(() => { queued = false; apply(); });
        }).observe(document.body, { childList: true, subtree: true });
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start);
    else start();
})();
