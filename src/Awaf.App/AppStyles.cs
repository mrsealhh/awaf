namespace Awaf.App;

/// <summary>Global CSS for Awaf. Colors are tokenized so every portal / overlay can share the same scoped theme.</summary>
public static class AppStyles
{
    public const string Css = """
        .app, .app-scope {
            --bg: #050e13;
            --glass-1: rgba(255, 255, 255, 0.035);
            --glass-2: rgba(255, 255, 255, 0.065);
            --glass-highlight: rgba(255, 255, 255, 0.07);
            --panel: rgba(8, 22, 29, 0.82);
            --panel-solid: #0a1a22;
            --sidebar-bg: rgba(4, 14, 19, 0.42);
            --hover: rgba(255, 255, 255, 0.045);
            --row-hover: rgba(255, 255, 255, 0.038);
            --table-head: rgba(255, 255, 255, 0.02);
            --border-soft: rgba(140, 220, 226, 0.075);
            --border: rgba(140, 220, 226, 0.12);
            --border-strong: rgba(140, 220, 226, 0.23);
            --text: #ecf9fb;
            --text-2: #a7c6cc;
            --muted: #75959d;
            --faint: #506f77;
            --danger: #ff7f7f;
            --success: #52e0b5;
            --warning: #ffc45c;
            --code-bg: rgba(2, 11, 16, 0.74);
            --code-text: #b9d7dd;
            --tok-keyword: #ff8fc7;
            --tok-type: #7fd4ff;
            --tok-string: #8cecc2;
            --tok-comment: #6e8f98;
            --tok-number: #ffc777;
            --tok-property: #78e6df;
            --tok-function: #8fb9ff;
            --tok-operator: #b7cbd4;
            --ql-bg: rgba(3, 11, 16, 0.75);
            --toast-bg: #0c2029;
            --hero-a: rgba(11, 42, 49, 0.94);
            --hero-b: rgba(8, 25, 35, 0.90);
            --hero-c: rgba(7, 18, 28, 0.92);
            --grid-line: rgba(130, 215, 225, 0.032);
            --scrollbar-thumb: rgba(160, 220, 228, 0.18);
            --scrollbar-track: rgba(255, 255, 255, 0.015);
            --shadow: 0 22px 64px rgba(0, 0, 0, 0.36);

            /* Aurora (default accent) */
            --accent: #5ff2e0;
            --accent-2: #68b8ff;
            --accent-hover: #8affef;
            --accent-ink: #04211f;
            --accent-soft: rgba(95, 242, 224, 0.12);
            --accent-border: rgba(95, 242, 224, 0.34);
            --accent-faint: rgba(95, 242, 224, 0.03);
            --accent-shadow: rgba(45, 220, 205, 0.18);
            --row-selected: rgba(95, 242, 224, 0.115);
            --glow-a: rgba(24, 220, 205, 0.27);
            --glow-b: rgba(64, 128, 255, 0.20);
            --glow-c: rgba(146, 91, 255, 0.13);
        }

        .app.accent-azure, .app-scope.accent-azure {
            --accent: #6cb6ff;
            --accent-2: #8b8cff;
            --accent-hover: #93cbff;
            --accent-ink: #061a2e;
            --accent-soft: rgba(108, 182, 255, 0.13);
            --accent-border: rgba(108, 182, 255, 0.36);
            --accent-faint: rgba(108, 182, 255, 0.035);
            --accent-shadow: rgba(84, 154, 255, 0.22);
            --row-selected: rgba(108, 182, 255, 0.13);
            --glow-a: rgba(50, 140, 255, 0.24);
            --glow-b: rgba(118, 98, 255, 0.22);
            --glow-c: rgba(40, 210, 200, 0.14);
        }

        .app.accent-violet, .app-scope.accent-violet {
            --accent: #b69cff;
            --accent-2: #ff8bd8;
            --accent-hover: #cdb9ff;
            --accent-ink: #190b36;
            --accent-soft: rgba(182, 156, 255, 0.13);
            --accent-border: rgba(182, 156, 255, 0.36);
            --accent-faint: rgba(182, 156, 255, 0.035);
            --accent-shadow: rgba(150, 110, 255, 0.22);
            --row-selected: rgba(182, 156, 255, 0.13);
            --glow-a: rgba(142, 100, 255, 0.26);
            --glow-b: rgba(255, 100, 200, 0.16);
            --glow-c: rgba(50, 200, 220, 0.14);
        }

        .app.accent-ember, .app-scope.accent-ember {
            --accent: #ffb45c;
            --accent-2: #ff7b7b;
            --accent-hover: #ffca8a;
            --accent-ink: #2c1600;
            --accent-soft: rgba(255, 180, 92, 0.13);
            --accent-border: rgba(255, 180, 92, 0.36);
            --accent-faint: rgba(255, 180, 92, 0.035);
            --accent-shadow: rgba(255, 150, 70, 0.20);
            --row-selected: rgba(255, 180, 92, 0.13);
            --glow-a: rgba(255, 150, 70, 0.22);
            --glow-b: rgba(255, 90, 110, 0.16);
            --glow-c: rgba(40, 200, 190, 0.12);
        }

        .app.theme-light, .app-scope.theme-light {
            --bg: #e8f1f2;
            --glass-1: rgba(255, 255, 255, 0.62);
            --glass-2: rgba(255, 255, 255, 0.90);
            --glass-highlight: rgba(255, 255, 255, 0.9);
            --panel: rgba(255, 255, 255, 0.80);
            --panel-solid: #f8fcfc;
            --sidebar-bg: rgba(255, 255, 255, 0.30);
            --hover: rgba(10, 56, 64, 0.05);
            --row-hover: rgba(10, 56, 64, 0.045);
            --table-head: rgba(10, 60, 68, 0.028);
            --border-soft: rgba(12, 62, 70, 0.085);
            --border: rgba(12, 62, 70, 0.14);
            --border-strong: rgba(12, 62, 70, 0.25);
            --text: #0c2429;
            --text-2: #3c5a61;
            --muted: #648087;
            --faint: #8ba4aa;
            --danger: #d63d3d;
            --success: #0c9b74;
            --warning: #b26b0a;
            --code-bg: #f1f7f9;
            --code-text: #26464e;
            --tok-keyword: #c02a7c;
            --tok-type: #0d6ea8;
            --tok-string: #0a7d63;
            --tok-comment: #7c969d;
            --tok-number: #a85b00;
            --tok-property: #087f82;
            --tok-function: #275fc1;
            --tok-operator: #506c74;
            --ql-bg: #edf5f6;
            --toast-bg: #ffffff;
            --hero-a: rgba(255, 255, 255, 0.95);
            --hero-b: rgba(241, 251, 250, 0.92);
            --hero-c: rgba(233, 247, 247, 0.94);
            --grid-line: rgba(12, 70, 80, 0.04);
            --scrollbar-thumb: rgba(12, 60, 70, 0.20);
            --scrollbar-track: rgba(12, 60, 70, 0.03);
            --shadow: 0 22px 60px rgba(24, 62, 70, 0.13);

            --accent: #0b8e90;
            --accent-2: #2478c9;
            --accent-hover: #077a7c;
            --accent-ink: #ffffff;
            --accent-soft: rgba(11, 142, 144, 0.10);
            --accent-border: rgba(11, 142, 144, 0.32);
            --accent-faint: rgba(11, 142, 144, 0.025);
            --accent-shadow: rgba(11, 142, 144, 0.18);
            --row-selected: rgba(11, 142, 144, 0.105);
            --glow-a: rgba(40, 196, 190, 0.22);
            --glow-b: rgba(90, 160, 255, 0.18);
            --glow-c: rgba(160, 130, 255, 0.13);
        }

        .app.theme-light.accent-azure, .app-scope.theme-light.accent-azure {
            --accent: #1b6fc9;
            --accent-2: #5b62d8;
            --accent-hover: #145fb3;
            --accent-ink: #ffffff;
            --accent-soft: rgba(27, 111, 201, 0.10);
            --accent-border: rgba(27, 111, 201, 0.32);
            --accent-faint: rgba(27, 111, 201, 0.025);
            --accent-shadow: rgba(27, 111, 201, 0.18);
            --row-selected: rgba(27, 111, 201, 0.105);
            --glow-a: rgba(70, 150, 255, 0.20);
            --glow-b: rgba(110, 104, 255, 0.18);
            --glow-c: rgba(40, 190, 200, 0.12);
        }

        .app.theme-light.accent-violet, .app-scope.theme-light.accent-violet {
            --accent: #7047cf;
            --accent-2: #c43f9b;
            --accent-hover: #5f38bb;
            --accent-ink: #ffffff;
            --accent-soft: rgba(112, 71, 207, 0.10);
            --accent-border: rgba(112, 71, 207, 0.32);
            --accent-faint: rgba(112, 71, 207, 0.025);
            --accent-shadow: rgba(112, 71, 207, 0.18);
            --row-selected: rgba(112, 71, 207, 0.105);
            --glow-a: rgba(150, 110, 255, 0.20);
            --glow-b: rgba(255, 110, 200, 0.14);
            --glow-c: rgba(60, 180, 210, 0.12);
        }

        .app.theme-light.accent-ember, .app-scope.theme-light.accent-ember {
            --accent: #b85e12;
            --accent-2: #d2463f;
            --accent-hover: #9f4e0b;
            --accent-ink: #ffffff;
            --accent-soft: rgba(184, 94, 18, 0.10);
            --accent-border: rgba(184, 94, 18, 0.32);
            --accent-faint: rgba(184, 94, 18, 0.025);
            --accent-shadow: rgba(184, 94, 18, 0.18);
            --row-selected: rgba(184, 94, 18, 0.105);
            --glow-a: rgba(255, 160, 80, 0.20);
            --glow-b: rgba(255, 100, 105, 0.14);
            --glow-c: rgba(40, 180, 170, 0.10);
        }

        .app, .app-scope {
            color: var(--text);
            font-family: "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "PingFang SC", "Noto Sans SC", sans-serif;
            font-size: 13px;
        }

        .app *, .app-scope * {
            scrollbar-width: thin;
            scrollbar-color: var(--scrollbar-thumb) var(--scrollbar-track);
        }

        .app {
            width: 100%;
            height: 100%;
            position: relative;
            overflow: hidden;
            background-color: var(--bg);
        }

        .app.reduce-motion * {
            transition: none;
            animation: none;
        }

        /* ---------- Ambient backdrop ---------- */
        .bg-layer { position: absolute; left: 0; top: 0; right: 0; bottom: 0; z-index: 0; overflow: hidden; pointer-events: none; background-color: var(--bg); }
        .bg-glow { position: absolute; border-radius: 999px; }
        .glow-a { width: 780px; height: 780px; left: -240px; top: -300px; background-image: radial-gradient(circle, var(--glow-a), transparent 68%); }
        .glow-b { width: 760px; height: 760px; right: -220px; top: -280px; background-image: radial-gradient(circle, var(--glow-b), transparent 68%); }
        .glow-c { width: 860px; height: 860px; right: 16%; bottom: -580px; background-image: radial-gradient(circle, var(--glow-c), transparent 68%); }
        .bg-grid {
            position: absolute; left: 0; top: 0; right: 0; bottom: 0;
            background-image: linear-gradient(var(--grid-line) 1px, transparent 1px), linear-gradient(90deg, var(--grid-line) 1px, transparent 1px);
            background-size: 44px 44px;
        }
        .app-content { position: relative; z-index: 1; width: 100%; height: 100%; display: flex; flex-direction: column; overflow: hidden; }

        .resize-edge { position: absolute; z-index: 80; }
        .re-n { top: 0; left: 8px; right: 8px; height: 4px; cursor: n-resize; }
        .re-s { bottom: 0; left: 8px; right: 8px; height: 4px; cursor: s-resize; }
        .re-w { left: 0; top: 8px; bottom: 8px; width: 4px; cursor: w-resize; }
        .re-e { right: 0; top: 8px; bottom: 8px; width: 4px; cursor: e-resize; }
        .re-nw { left: 0; top: 0; width: 8px; height: 8px; cursor: nw-resize; }
        .re-ne { right: 0; top: 0; width: 8px; height: 8px; cursor: ne-resize; }
        .re-sw { left: 0; bottom: 0; width: 8px; height: 8px; cursor: sw-resize; }
        .re-se { right: 0; bottom: 0; width: 8px; height: 8px; cursor: se-resize; }

        /* ---------- Shared controls ---------- */
        .btn, .icon-btn, .seg-btn, .seg-opt, .th, .crumb, .caption-btn, .fav-tile, .side-home, .ctx-quick-btn, .switch, .accent-swatch, .quick-card, .cmdk-trigger, .home-pin-chip, .cmdk-item, .ctx-item, .file-row, .icon-card {
            font-family: inherit;
            box-sizing: border-box;
        }
        .btn {
            height: 32px; padding: 0 12px; flex-shrink: 0;
            display: flex; align-items: center; justify-content: center; gap: 6px;
            border: 1px solid var(--border); border-radius: 10px;
            background-color: var(--glass-1); color: var(--text-2);
            font-size: 11.5px; font-weight: 600; white-space: nowrap; cursor: pointer;
        }
        .btn:hover { background-color: var(--glass-2); border-color: var(--border-strong); color: var(--text); }
        .btn.primary { background-image: linear-gradient(135deg, var(--accent), var(--accent-2)); background-color: var(--accent); border-color: transparent; color: var(--accent-ink); font-weight: 700; box-shadow: 0 6px 18px var(--accent-shadow); }
        .btn.primary:hover { background-color: var(--accent-hover); background-image: none; color: var(--accent-ink); border-color: transparent; }
        .btn.danger { color: var(--danger); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .btn.danger-solid { background-color: #d94848; border-color: #d94848; color: #ffffff; font-weight: 700; }
        .btn.danger-solid:hover { background-color: #e75a5a; border-color: #e75a5a; color: #ffffff; }
        .btn.ghost { border-color: transparent; background-color: transparent; }
        .btn.sm { height: 28px; padding: 0 10px; font-size: 11px; border-radius: 8px; }
        .btn.disabled { opacity: 0.42; cursor: default; }
        .btn.disabled:hover { background-color: var(--glass-1); border-color: var(--border); color: var(--text-2); }
        .btn.primary.disabled:hover { background-color: var(--accent); background-image: linear-gradient(135deg, var(--accent), var(--accent-2)); color: var(--accent-ink); border-color: transparent; }
        .icon-btn {
            width: 30px; height: 30px; padding: 0; flex-shrink: 0;
            display: flex; align-items: center; justify-content: center;
            border: 1px solid transparent; border-radius: 9px;
            background-color: transparent; color: var(--text-2); cursor: pointer;
        }
        .icon-btn:hover { background-color: var(--glass-2); color: var(--text); }
        .icon-btn.disabled { opacity: 0.30; cursor: default; }
        .icon-btn.disabled:hover { background-color: transparent; color: var(--text-2); }
        .icon-btn.is-active { background-color: var(--accent-soft); color: var(--accent); border-color: var(--accent-border); }
        .icon-btn.danger-hover:hover { color: var(--danger); background-color: var(--accent-soft); }
        .seg { display: flex; align-items: center; gap: 2px; padding: 2px; border: 1px solid var(--border); border-radius: 10px; background-color: var(--glass-1); flex-shrink: 0; }
        .seg-btn {
            width: 28px; height: 28px; padding: 0; flex-shrink: 0;
            display: flex; align-items: center; justify-content: center;
            border: 1px solid transparent; border-radius: 8px;
            background-color: transparent; color: var(--text-2); cursor: pointer;
        }
        .seg-btn:hover { color: var(--text); background-color: var(--glass-2); }
        .seg-btn.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--accent); }
        .seg-opt {
            height: 28px; padding: 0 10px; flex-shrink: 0;
            display: flex; align-items: center; gap: 5px;
            border: 1px solid transparent; border-radius: 8px;
            background-color: transparent; color: var(--text-2); font-size: 10.5px; font-weight: 600; cursor: pointer; white-space: nowrap;
        }
        .seg-opt:hover { color: var(--text); }
        .seg-opt.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--accent); font-weight: 700; }
        .flex-spacer { flex: 1; min-width: 0; }

        /* ---------- Icon tones ---------- */
        .tone-teal { background-color: rgba(95, 242, 224, 0.13); color: #7df5e8; }
        .tone-sky { background-color: rgba(104, 199, 255, 0.13); color: #84d4ff; }
        .tone-azure { background-color: rgba(108, 182, 255, 0.14); color: #90cbff; }
        .tone-blue { background-color: rgba(130, 160, 255, 0.14); color: #a3bbff; }
        .tone-mint { background-color: rgba(79, 224, 176, 0.13); color: #79efcc; }
        .tone-amber { background-color: rgba(255, 196, 92, 0.14); color: #ffd685; }
        .tone-violet { background-color: rgba(182, 156, 255, 0.14); color: #d0bdff; }
        .tone-rose { background-color: rgba(255, 125, 170, 0.14); color: #ffa3c5; }
        .tone-orange { background-color: rgba(255, 150, 90, 0.14); color: #ffb883; }
        .tone-coral { background-color: rgba(255, 117, 117, 0.14); color: #ffa2a2; }
        .tone-slate { background-color: rgba(160, 180, 195, 0.12); color: #bccfd8; }
        .tone-indigo { background-color: rgba(128, 140, 255, 0.15); color: #aab3ff; }
        .tone-cyan { background-color: rgba(70, 210, 240, 0.14); color: #86e6f7; }
        .tone-pink { background-color: rgba(255, 120, 210, 0.14); color: #ffa3e4; }

        .theme-light .tone-teal { background-color: rgba(11, 142, 144, 0.11); color: #08777a; }
        .theme-light .tone-sky { background-color: rgba(20, 120, 190, 0.10); color: #0e6ba8; }
        .theme-light .tone-azure { background-color: rgba(27, 111, 201, 0.11); color: #185fab; }
        .theme-light .tone-blue { background-color: rgba(58, 90, 205, 0.11); color: #354fb5; }
        .theme-light .tone-mint { background-color: rgba(12, 150, 110, 0.11); color: #0b7d5e; }
        .theme-light .tone-amber { background-color: rgba(196, 126, 20, 0.13); color: #99610a; }
        .theme-light .tone-violet { background-color: rgba(112, 71, 207, 0.11); color: #6641bd; }
        .theme-light .tone-rose { background-color: rgba(198, 62, 112, 0.11); color: #aa355f; }
        .theme-light .tone-orange { background-color: rgba(202, 94, 26, 0.12); color: #a54e14; }
        .theme-light .tone-coral { background-color: rgba(205, 62, 62, 0.11); color: #b43636; }
        .theme-light .tone-slate { background-color: rgba(82, 106, 118, 0.11); color: #4d6470; }
        .theme-light .tone-indigo { background-color: rgba(76, 86, 196, 0.11); color: #434dae; }
        .theme-light .tone-cyan { background-color: rgba(10, 130, 156, 0.11); color: #0b7188; }
        .theme-light .tone-pink { background-color: rgba(183, 58, 151, 0.11); color: #9e3182; }

        /* ---------- Title bar ---------- */
        .titlebar {
            height: 54px; flex-shrink: 0; display: flex; align-items: center; gap: 6px;
            padding: 0 0 0 14px; border-bottom: 1px solid var(--border-soft);
        }
        .title-brand { width: 252px; height: 100%; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 0 10px 0 2px; }
        .title-logo { width: 30px; height: 30px; border-radius: 10px; overflow: hidden; display: flex; align-items: center; justify-content: center; box-shadow: 0 4px 16px var(--accent-shadow); flex-shrink: 0; }
        .title-name { font-size: 17px; font-weight: 800; color: var(--text); letter-spacing: -0.3px; }
        .title-pill { margin-left: 2px; padding: 2px 7px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 8.5px; font-weight: 800; letter-spacing: 1.2px; }
        .title-center { flex: 2 1 0; min-width: 0; max-width: 780px; display: flex; align-items: center; gap: 8px; }
        .title-nav { flex-shrink: 0; display: flex; align-items: center; gap: 2px; padding: 3px; border: 1px solid var(--border-soft); border-radius: 12px; background-color: var(--glass-1); }
        .title-icon { width: 30px; height: 30px; border-radius: 9px; color: var(--text-2); }
        .search-box {
            flex: 1; min-width: 110px; height: 36px; display: flex; align-items: center; gap: 8px;
            padding: 0 7px 0 12px; border-radius: 12px; border: 1px solid var(--border);
            background-color: var(--glass-1); box-shadow: inset 0 1px 0 var(--glass-highlight);
        }
        .search-box:focus-within { border-color: var(--accent-border); background-color: var(--glass-2); }
        .search-icon { color: var(--accent); flex-shrink: 0; }
        .search-input {
            flex: 1; min-width: 0; height: 34px; padding: 0; border: none; border-radius: 0;
            background-color: transparent; color: var(--text); font-size: 12.5px; box-shadow: none; outline: none;
        }
        .search-kbd { flex-shrink: 0; padding: 2px 7px; border-radius: 6px; border: 1px solid var(--border); background-color: var(--glass-2); color: var(--muted); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .search-clear { width: 24px; height: 24px; border-radius: 7px; }
        .cmdk-trigger { flex-shrink: 0; height: 36px; padding: 0 10px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 10.5px; font-weight: 600; }
        .cmdk-trigger:hover { border-color: var(--accent-border); color: var(--accent); background-color: var(--accent-soft); }
        .title-drag-flex { flex: 1; min-width: 12px; height: 100%; }
        .title-actions { flex-shrink: 0; display: flex; align-items: center; gap: 2px; padding: 0 4px; }
        .title-captions { flex-shrink: 0; display: flex; align-items: stretch; height: 100%; }
        .caption-btn { width: 46px; height: 100%; padding: 0; flex-shrink: 0; display: flex; align-items: center; justify-content: center; border: none; border-radius: 0; background-color: transparent; color: var(--text-2); cursor: pointer; }
        .caption-btn:hover { background-color: var(--hover); color: var(--text); }
        .caption-btn.close:hover { background-color: #e5484d; color: #ffffff; }

        /* ---------- Workspace & sidebar ---------- */
        .workspace { flex: 1; min-height: 0; display: flex; overflow: hidden; }
        .sidebar { width: 262px; flex-shrink: 0; min-height: 0; display: flex; flex-direction: column; border-right: 1px solid var(--border-soft); background-color: var(--sidebar-bg); }
        .sidebar-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; gap: 10px; padding: 12px 12px 8px 12px; }
        .sidebar-foot { height: 46px; flex-shrink: 0; display: flex; align-items: center; gap: 6px; padding: 0 12px; border-top: 1px solid var(--border-soft); }
        .side-home {
            width: 100%; flex-shrink: 0; display: flex; align-items: center; gap: 10px;
            padding: 9px 10px; border-radius: 14px; border: 1px solid var(--border-soft);
            background-color: var(--glass-1); color: var(--text); cursor: pointer; text-align: left;
        }
        .side-home:hover { border-color: var(--border-strong); background-color: var(--glass-2); }
        .side-home.is-active { border-color: var(--accent-border); background-image: linear-gradient(135deg, var(--accent-soft), var(--glass-1)); }
        .home-orb { width: 34px; height: 34px; flex-shrink: 0; border-radius: 11px; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); color: var(--accent); border: 1px solid var(--accent-border); }
        .side-home-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .side-home-title { font-size: 13px; font-weight: 700; color: var(--text); white-space: nowrap; }
        .side-home-sub { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .side-home-arrow { color: var(--faint); flex-shrink: 0; }
        .side-section { flex-shrink: 0; display: flex; flex-direction: column; gap: 7px; }
        .side-heading { min-height: 22px; display: flex; align-items: center; gap: 6px; padding: 0 4px; }
        .side-heading-title { font-size: 11px; font-weight: 700; color: var(--text-2); letter-spacing: 0.3px; }
        .side-heading-tag { margin-left: auto; font-size: 8px; font-weight: 800; color: var(--faint); letter-spacing: 1px; }
        .side-heading-count { margin-left: auto; padding: 1px 6px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); font-size: 9.5px; font-weight: 700; }
        .side-add { width: 24px; height: 24px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-shrink: 0; }
        .fav-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 5px; }
        .fav-tile {
            display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 6px;
            padding: 9px 3px 8px 3px; border-radius: 13px; border: 1px solid transparent;
            background-color: transparent; color: var(--text-2); cursor: pointer;
        }
        .fav-tile:hover { background-color: var(--hover); border-color: var(--border-soft); color: var(--text); }
        .fav-tile.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--text); }
        .fav-icon { width: 34px; height: 34px; border-radius: 11px; display: flex; align-items: center; justify-content: center; flex-shrink: 0; }
        .fav-label { font-size: 10.5px; font-weight: 600; white-space: nowrap; max-width: 100%; overflow: hidden; text-overflow: ellipsis; }
        .side-pinned { gap: 2px; }
        .pinned-row { height: 32px; display: flex; align-items: center; gap: 8px; padding: 0 5px 0 9px; border-radius: 10px; border: 1px solid transparent; cursor: pointer; }
        .pinned-row:hover { background-color: var(--hover); }
        .pinned-row.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); }
        .pinned-icon { color: var(--accent); flex-shrink: 0; }
        .pinned-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .unpin-btn { width: 24px; height: 24px; border-radius: 7px; opacity: 0.55; flex-shrink: 0; }
        .pinned-row:hover .unpin-btn { opacity: 1; }
        .side-drives { gap: 2px; }
        .drive-row { display: flex; align-items: flex-start; gap: 9px; padding: 7px 8px; border-radius: 12px; border: 1px solid transparent; cursor: pointer; }
        .drive-row:hover { background-color: var(--hover); border-color: var(--border-soft); }
        .drive-row.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); }
        .drive-icon { width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--text-2); border: 1px solid var(--border-soft); }
        .drive-row.is-active .drive-icon { color: var(--accent); background-color: var(--accent-soft); border-color: var(--accent-border); }
        .drive-body { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 5px; }
        .drive-top { display: flex; align-items: center; gap: 6px; min-width: 0; }
        .drive-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 600; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .drive-tag { flex-shrink: 0; padding: 1px 5px; border-radius: 5px; background-color: var(--glass-1); color: var(--muted); font-size: 8px; font-weight: 800; letter-spacing: 0.3px; }
        .drive-meter { width: 100%; height: 4px; border-radius: 999px; background-color: var(--glass-2); overflow: hidden; }
        .drive-meter.big { height: 6px; }
        .drive-fill { height: 100%; border-radius: 999px; background-image: linear-gradient(90deg, var(--accent), var(--accent-2)); }
        .drive-fill.is-full { background-image: linear-gradient(90deg, #ffa25c, #ff6666); }
        .drive-meta { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .side-empty { padding: 4px 6px; font-size: 10.5px; color: var(--muted); }
        .side-tabs { gap: 2px; }
        .tab-row { height: 36px; flex-shrink: 0; display: flex; align-items: center; gap: 8px; padding: 0 4px 0 7px; border-radius: 11px; border: 1px solid transparent; cursor: pointer; }
        .tab-row:hover { background-color: var(--hover); }
        .tab-row.is-active { background-image: linear-gradient(135deg, var(--accent-soft), var(--glass-1)); border-color: var(--accent-border); box-shadow: inset 2px 0 0 var(--accent); }
        .tab-icon { width: 24px; height: 24px; border-radius: 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--text-2); }
        .tab-row.is-active .tab-icon { background-color: var(--accent); color: var(--accent-ink); }
        .tab-text { flex: 1; min-width: 0; }
        .tab-title { font-size: 12px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tab-row.is-active .tab-title { color: var(--text); font-weight: 700; }
        .tab-pin { color: var(--accent); flex-shrink: 0; margin-right: 5px; }
        .tab-close { width: 24px; height: 24px; border-radius: 7px; opacity: 0; flex-shrink: 0; }
        .tab-row:hover .tab-close, .tab-row.is-active .tab-close { opacity: 0.8; }
        .tab-close:hover { opacity: 1; background-color: var(--glass-2); }
        .side-settings { height: 32px; padding: 0 9px; gap: 7px; font-size: 11.5px; color: var(--text-2); border-radius: 9px; }
        .side-version { font-size: 10px; color: var(--faint); padding-right: 2px; }

        /* ---------- Main area & toolbar ---------- */
        .main-area { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 10px; padding: 10px 12px 0 12px; overflow: hidden; }
        .content-split { flex: 1; min-height: 0; display: flex; gap: 10px; overflow: hidden; }
        .toolbar { height: 44px; flex-shrink: 0; display: flex; align-items: center; gap: 8px; }
        .breadcrumbs {
            flex: 1; min-width: 0; height: 38px; display: flex; align-items: center; gap: 3px;
            padding: 0 6px 0 12px; border: 1px solid var(--border); border-radius: 13px;
            background-color: var(--glass-1); box-shadow: inset 0 1px 0 var(--glass-highlight); cursor: text; overflow: hidden;
        }
        .breadcrumbs:hover { border-color: var(--border-strong); }
        .crumb-home-icon { color: var(--accent); flex-shrink: 0; }
        .crumb-sep { color: var(--faint); flex-shrink: 0; }
        .crumb { height: 28px; padding: 0 8px; flex-shrink: 0; display: flex; align-items: center; border: none; border-radius: 8px; background-color: transparent; color: var(--text-2); font-size: 12px; font-weight: 600; cursor: pointer; white-space: nowrap; }
        .crumb:hover { background-color: var(--glass-2); color: var(--text); }
        .crumb.is-current { color: var(--text); font-weight: 700; }
        .crumb-edit { width: 26px; height: 26px; border-radius: 8px; margin-left: 2px; opacity: 0.65; flex-shrink: 0; }
        .breadcrumbs:hover .crumb-edit { opacity: 1; }
        .address-wrap {
            flex: 1; min-width: 0; height: 38px; display: flex; align-items: center; gap: 8px;
            padding: 0 5px 0 12px; border: 1px solid var(--accent-border); border-radius: 13px;
            background-color: var(--glass-2); box-shadow: 0 0 0 3px var(--accent-soft);
        }
        .address-icon { color: var(--accent); flex-shrink: 0; }
        .address-input { flex: 1; min-width: 0; height: 34px; padding: 0; border: none; border-radius: 0; background-color: transparent; color: var(--text); font-size: 12.5px; box-shadow: none; }
        .toolbar-actions { flex-shrink: 0; display: flex; align-items: center; gap: 2px; }
        .tb-icon { width: 32px; height: 32px; border-radius: 10px; }
        .tb-new { height: 34px; padding: 0 11px; border-radius: 11px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); }
        .tb-new:hover { background-color: var(--accent-border); color: var(--accent-ink); border-color: transparent; }
        .toolbar-sep { width: 1px; height: 20px; margin: 0 5px; background-color: var(--border); flex-shrink: 0; }
        .view-seg { margin: 0 2px; }

        /* ---------- File card: details & icons ---------- */
        .file-card {
            flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; overflow: hidden;
            border: 1px solid var(--border); border-radius: 18px; background-color: var(--panel); box-shadow: var(--shadow);
            backdrop-filter: blur(24px) saturate(145%);
        }
        .file-head {
            height: 36px; flex-shrink: 0; display: grid; grid-template-columns: minmax(0, 1fr) 144px 120px 82px;
            align-items: center; column-gap: 8px; padding: 0 18px;
            border-bottom: 1px solid var(--border-soft); background-color: var(--table-head);
        }
        .file-head.is-search { grid-template-columns: minmax(0, 1fr) 160px 136px 78px; }
        .th { height: 30px; padding: 0 6px; margin: 0 -6px; display: flex; align-items: center; justify-content: flex-start; gap: 4px; border: none; border-radius: 7px; background-color: transparent; color: var(--muted); font-size: 10.5px; font-weight: 700; letter-spacing: 0.2px; cursor: pointer; white-space: nowrap; }
        .th:hover { color: var(--text); background-color: var(--hover); }
        .th.is-active { color: var(--text); }
        .th.static { cursor: default; }
        .th.static:hover { background-color: transparent; color: var(--muted); }
        .th.align-right { justify-content: flex-end; }
        .th-sort-icon { color: var(--accent); flex-shrink: 0; }
        .file-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; padding: 3px 0 7px 0; }
        .file-row {
            height: 38px; flex-shrink: 0; display: grid; grid-template-columns: minmax(0, 1fr) 144px 120px 82px;
            align-items: center; column-gap: 8px; margin: 0 6px 2px 6px; padding: 0 12px;
            border-radius: 10px; border: 1px solid transparent; cursor: default;
        }
        .file-row.is-search { grid-template-columns: minmax(0, 1fr) 160px 136px 78px; }
        .file-row:hover { background-color: var(--row-hover); }
        .file-row.is-selected { background-image: linear-gradient(90deg, var(--row-selected), var(--accent-faint)); border-color: var(--accent-border); box-shadow: inset 2px 0 0 var(--accent); }
        .file-row.is-cut { opacity: 0.55; }
        .cell { min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .cell-name { display: flex; align-items: center; gap: 9px; }
        .file-icon { width: 26px; height: 26px; border-radius: 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .file-name { flex: 1; min-width: 0; color: var(--text); font-size: 12.5px; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .file-row.is-selected .file-name { font-weight: 600; }
        .file-link { color: var(--faint); flex-shrink: 0; }
        .cut-pill { flex-shrink: 0; padding: 1px 6px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 8.5px; font-weight: 800; }
        .cell-muted { color: var(--muted); font-size: 11.5px; }
        .cell-size { text-align: right; }
        .load-more { height: 48px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; gap: 10px; border-top: 1px solid var(--border-soft); }
        .load-more-text { font-size: 11px; color: var(--muted); white-space: nowrap; }
        .file-state { flex: 1; min-height: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; padding: 30px; }
        .state-icon { width: 68px; height: 68px; border-radius: 22px; display: flex; align-items: center; justify-content: center; margin-bottom: 6px; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .state-icon.is-error { background-color: var(--accent-soft); border-color: var(--border-strong); color: var(--danger); }
        .state-title { font-size: 15px; font-weight: 700; color: var(--text); }
        .state-detail { max-width: 520px; font-size: 12px; line-height: 19px; color: var(--muted); text-align: center; white-space: normal; word-break: break-all; }
        .state-actions { display: flex; align-items: center; gap: 8px; margin-top: 8px; }
        .search-banner {
            min-height: 58px; flex-shrink: 0; display: flex; align-items: center; gap: 10px;
            padding: 8px 14px; border-bottom: 1px solid var(--border-soft);
            background-image: linear-gradient(90deg, var(--accent-soft), transparent);
        }
        .search-banner-icon { width: 32px; height: 32px; border-radius: 10px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .search-banner-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .search-banner-title { font-size: 12.5px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .search-banner-sub { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .search-banner-chips { display: flex; flex-wrap: nowrap; gap: 6px; overflow: hidden; }
        .search-chip { flex-shrink: 0; padding: 1px 7px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 10px; font-weight: 600; white-space: nowrap; }
        .search-banner-warning { font-size: 10.5px; color: var(--danger); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .icons-head { height: 42px; flex-shrink: 0; display: flex; align-items: center; gap: 8px; padding: 0 18px; border-bottom: 1px solid var(--border-soft); }
        .icons-head-title { font-size: 11px; font-weight: 700; color: var(--text-2); white-space: nowrap; }
        .icons-head-hint { font-size: 10.5px; color: var(--faint); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .icon-grid { display: flex; flex-wrap: wrap; align-content: flex-start; gap: 6px; padding: 12px 12px 16px 12px; }
        .icon-card {
            width: 134px; height: 150px; flex-shrink: 0; position: relative;
            display: flex; flex-direction: column; align-items: center; gap: 5px;
            padding: 12px 7px 8px 7px; border-radius: 15px; border: 1px solid transparent; cursor: default;
        }
        .icon-card:hover { background-color: var(--row-hover); border-color: var(--border-soft); }
        .icon-card.is-selected { background-color: var(--row-selected); border-color: var(--accent-border); box-shadow: 0 8px 24px var(--accent-shadow); }
        .icon-card.is-cut { opacity: 0.55; }
        .icon-thumb { position: relative; width: 84px; height: 84px; border-radius: 22px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; overflow: hidden; }
        .icon-thumb.has-image { width: 80px; height: 80px; padding: 0; border-radius: 18px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .icon-image { width: 100%; height: 100%; object-fit: cover; border-radius: 18px; }
        .icon-glyph { flex-shrink: 0; }
        .icon-ext { position: absolute; right: 6px; bottom: 6px; padding: 1px 4px; border-radius: 5px; border: 1px solid var(--border-soft); background-color: var(--bg); color: var(--text-2); font-size: 8px; font-weight: 800; letter-spacing: 0.2px; }
        .icon-name { width: 100%; text-align: center; font-size: 11.5px; font-weight: 600; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .icon-meta { width: 100%; text-align: center; font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .icon-cut { position: absolute; top: 8px; right: 8px; }
        /* Compact multi-column list view */
        .list-grid { display: flex; flex-wrap: wrap; align-content: flex-start; gap: 2px 6px; padding: 12px 12px 18px 12px; }
        .list-item { width: 228px; height: 32px; flex-shrink: 0; display: flex; align-items: center; gap: 8px; padding: 0 8px 0 6px; border-radius: 9px; border: 1px solid transparent; cursor: default; }
        .list-item:hover { background-color: var(--row-hover); border-color: var(--border-soft); }
        .list-item.is-selected { background-color: var(--row-selected); border-color: var(--accent-border); }
        .list-item.is-cut { opacity: 0.55; }
        .list-icon { width: 24px; height: 24px; border-radius: 7px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .list-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 600; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .list-meta { flex-shrink: 0; max-width: 76px; font-size: 9px; color: var(--faint); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .list-link { color: var(--faint); flex-shrink: 0; }
        /* Photos gallery view */
        .photo-grid { display: flex; flex-wrap: wrap; align-content: flex-start; gap: 10px; padding: 14px 14px 18px 14px; }
        .photo-card { width: 212px; height: 212px; flex-shrink: 0; position: relative; display: flex; flex-direction: column; gap: 5px; padding: 8px 8px 9px 8px; border-radius: 18px; border: 1px solid var(--border-soft); background-color: var(--glass-1); cursor: default; }
        .photo-card:hover { background-color: var(--glass-2); border-color: var(--border-strong); }
        .photo-card.is-selected { background-color: var(--row-selected); border-color: var(--accent-border); box-shadow: 0 10px 28px var(--accent-shadow); }
        .photo-card.is-cut { opacity: 0.55; }
        .photo-thumb { position: relative; width: 100%; height: 148px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; overflow: hidden; border-radius: 13px; border: 1px solid var(--border-soft); }
        .photo-thumb.has-image { padding: 0; background-color: var(--glass-2); }
        .photo-image { width: 100%; height: 100%; object-fit: cover; border-radius: 12px; }
        .photo-glyph { flex-shrink: 0; }
        .photo-ext { position: absolute; right: 7px; bottom: 7px; padding: 1px 5px; border-radius: 5px; border: 1px solid var(--border-soft); background-color: var(--bg); color: var(--text-2); font-size: 8px; font-weight: 800; letter-spacing: 0.2px; }
        .photo-name { width: 100%; font-size: 12px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .photo-meta { width: 100%; font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .photo-cut { position: absolute; top: 14px; right: 14px; }
        /* Miller columns view */
        .columns-scroll { flex: 1; min-height: 0; overflow-x: auto; overflow-y: hidden; padding: 0; }
        .columns-strip { display: flex; flex-direction: row; align-items: stretch; height: 100%; min-width: 100%; }
        .column-pane { flex: 1 0 244px; min-width: 244px; max-width: 380px; height: 100%; min-height: 0; display: flex; flex-direction: column; overflow: hidden; border-right: 1px solid var(--border-soft); }
        .column-pane.is-root { flex-basis: 268px; min-width: 268px; max-width: 400px; }
        .column-pane.is-child { background-color: var(--glass-1); }
        .column-pane.is-child.is-loading { background-image: linear-gradient(180deg, var(--accent-faint), transparent 55%); }
        .column-pane-head { height: 34px; flex-shrink: 0; display: flex; align-items: center; gap: 6px; padding: 0 11px; border-bottom: 1px solid var(--border-soft); background-color: var(--table-head); }
        .column-pane-head-icon { color: var(--accent); flex-shrink: 0; }
        .column-pane-title { flex: 1; min-width: 0; font-size: 10.5px; font-weight: 700; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .column-pane-count { flex-shrink: 0; font-size: 9px; color: var(--faint); white-space: nowrap; }
        .column-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; padding: 5px 4px 8px 4px; }
        .column-row { height: 34px; flex-shrink: 0; display: flex; align-items: center; gap: 7px; padding: 0 7px 0 6px; margin-bottom: 1px; border-radius: 8px; border: 1px solid transparent; cursor: default; }
        .column-row:hover { background-color: var(--row-hover); border-color: var(--border-soft); }
        .column-row.is-trail { background-color: var(--accent-faint); border-color: var(--border-soft); }
        .column-row.is-selected { background-image: linear-gradient(90deg, var(--row-selected), var(--accent-faint)); border-color: var(--accent-border); box-shadow: inset 2px 0 0 var(--accent); }
        .column-row.is-cut { opacity: 0.55; }
        .column-row-icon { width: 22px; height: 22px; border-radius: 6px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .column-row-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 500; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .column-row.is-selected .column-row-name { font-weight: 700; }
        .column-row.is-trail .column-row-name { color: var(--text-2); }
        .column-row-link { color: var(--faint); flex-shrink: 0; }
        .column-row-chevron { color: var(--faint); flex-shrink: 0; }
        .column-row.is-selected .column-row-chevron { color: var(--accent); }
        .column-state { flex: 1; min-height: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 7px; padding: 18px 14px; text-align: center; }
        .column-state-icon { width: 40px; height: 40px; border-radius: 13px; display: flex; align-items: center; justify-content: center; background-color: var(--glass-1); border: 1px solid var(--border-soft); color: var(--muted); }
        .column-state-icon.is-error { color: var(--danger); border-color: rgba(255, 117, 117, 0.28); }
        .column-state-title { font-size: 11px; font-weight: 700; color: var(--text-2); }
        .column-state-detail { font-size: 10px; line-height: 15px; color: var(--muted); white-space: normal; word-break: break-word; }
        .column-spinner { width: 20px; height: 20px; border-radius: 999px; border: 2px solid var(--accent-border); border-top-color: var(--accent); flex-shrink: 0; animation: awaf-spin 1.1s linear infinite; }
        .column-truncated { flex-shrink: 0; padding: 8px 10px 4px 10px; margin-top: 2px; border-top: 1px solid var(--border-soft); font-size: 9.5px; line-height: 14px; color: var(--faint); text-align: center; white-space: normal; }
        .column-cap { flex: 0 0 178px; width: 178px; min-width: 178px; height: 100%; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; padding: 16px; text-align: center; background-color: var(--glass-1); }
        .column-cap-icon { width: 38px; height: 38px; border-radius: 12px; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .column-cap-title { font-size: 11px; font-weight: 700; color: var(--text-2); }
        .column-cap-detail { font-size: 10px; line-height: 15px; color: var(--muted); white-space: normal; }

        /* ---------- Preview pane ---------- */
        .preview-pane {
            width: 318px; flex-shrink: 0; min-height: 0; display: flex; flex-direction: column; overflow: hidden;
            border: 1px solid var(--border); border-radius: 18px; background-color: var(--panel); box-shadow: var(--shadow);
            backdrop-filter: blur(24px) saturate(145%);
        }
        .preview-head { height: 44px; flex-shrink: 0; display: flex; align-items: center; gap: 7px; padding: 0 10px 0 14px; border-bottom: 1px solid var(--border-soft); color: var(--text-2); }
        .preview-head-title { font-size: 12px; font-weight: 700; color: var(--text); }
        .preview-head-tag { font-size: 8px; font-weight: 800; color: var(--faint); letter-spacing: 1.1px; }
        .preview-close { width: 26px; height: 26px; border-radius: 8px; }
        .preview-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; }
        .preview-data { display: flex; flex-direction: column; gap: 12px; padding: 14px; }
        .preview-media {
            position: relative; height: 208px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; overflow: hidden;
            border-radius: 14px; border: 1px solid var(--border-soft);
            background-image: radial-gradient(circle at 28% 18%, var(--accent-soft), transparent 55%), linear-gradient(135deg, var(--glass-1), var(--glass-2));
        }
        .preview-image { width: 100%; height: 100%; object-fit: contain; }
        .preview-image-stage { width: 100%; height: 100%; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .preview-media.is-zoomed-in { align-items: flex-start; justify-content: flex-start; overflow: auto; }
        .preview-media.is-zoomed-out { align-items: center; justify-content: center; overflow: hidden; }
        .preview-media-badge { position: absolute; right: 8px; bottom: 8px; padding: 3px 8px; border-radius: 999px; border: 1px solid rgba(255, 255, 255, 0.14); background-color: rgba(0, 0, 0, 0.58); color: #effeff; font-size: 9.5px; font-weight: 600; }
        /* Audio & video metadata card */
        .preview-media-card { flex-shrink: 0; display: flex; flex-direction: column; overflow: hidden; border-radius: 14px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .preview-media-hero { flex-shrink: 0; display: flex; align-items: center; gap: 12px; padding: 13px 12px; border-bottom: 1px solid var(--border-soft); background-image: radial-gradient(circle at 18% 12%, var(--accent-soft), transparent 58%), linear-gradient(135deg, var(--glass-1), var(--glass-2)); }
        .preview-media-art { width: 56px; height: 56px; flex-shrink: 0; border-radius: 18px; display: flex; align-items: center; justify-content: center; border: 1px solid var(--border-soft); box-shadow: 0 10px 24px var(--accent-shadow); }
        .preview-media-info { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .preview-media-eyebrow { display: flex; align-items: center; gap: 6px; }
        .preview-media-container { padding: 2px 7px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 8.5px; font-weight: 800; letter-spacing: 0.7px; white-space: nowrap; }
        .preview-media-kind { font-size: 9px; font-weight: 700; color: var(--muted); letter-spacing: 0.4px; white-space: nowrap; }
        .preview-media-duration { font-size: 27px; line-height: 31px; font-weight: 800; letter-spacing: -0.5px; color: var(--text); white-space: nowrap; }
        .preview-media-duration-label { font-size: 9px; font-weight: 600; color: var(--faint); letter-spacing: 0.6px; }
        .preview-media-chips { display: flex; flex-wrap: wrap; align-items: center; gap: 5px; padding: 10px 12px 0 12px; }
        .preview-media-chip { padding: 3px 8px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); font-size: 9.5px; font-weight: 600; white-space: nowrap; }
        .preview-media-chip.is-accent { border-color: var(--accent-border); background-color: var(--accent-soft); color: var(--accent); }
        .preview-media-rows { display: flex; flex-direction: column; gap: 7px; padding: 11px 13px 12px 13px; }
        .preview-media-row { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; }
        .preview-media-key { flex-shrink: 0; font-size: 10.5px; line-height: 16px; color: var(--muted); }
        .preview-media-val { max-width: 190px; font-size: 11px; line-height: 16px; font-weight: 600; color: var(--text-2); text-align: right; white-space: normal; word-break: break-word; }
        .preview-media-row.is-title .preview-media-val { color: var(--text); font-weight: 700; }
        .preview-media-tags { display: flex; flex-direction: column; gap: 7px; padding: 11px 13px 12px 13px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .preview-data.is-large .preview-media-card { width: 100%; border-radius: 18px; }
        .preview-data.is-large .preview-media-hero { gap: 16px; padding: 20px 22px; }
        .preview-data.is-large .preview-media-art { width: 74px; height: 74px; border-radius: 22px; }
        .preview-data.is-large .preview-media-container { padding: 3px 10px; font-size: 10px; }
        .preview-data.is-large .preview-media-kind { font-size: 11px; }
        .preview-data.is-large .preview-media-duration { font-size: 40px; line-height: 46px; letter-spacing: -1px; }
        .preview-data.is-large .preview-media-duration-label { font-size: 10.5px; }
        .preview-data.is-large .preview-media-chips { gap: 7px; padding: 16px 22px 0 22px; }
        .preview-data.is-large .preview-media-chip { padding: 5px 12px; font-size: 11px; }
        .preview-data.is-large .preview-media-rows { gap: 10px; padding: 18px 22px 20px 22px; }
        .preview-data.is-large .preview-media-row { gap: 18px; }
        .preview-data.is-large .preview-media-key { font-size: 12px; line-height: 19px; }
        .preview-data.is-large .preview-media-val { max-width: 520px; font-size: 13px; line-height: 19px; }
        .preview-data.is-large .preview-media-tags { gap: 10px; padding: 18px 22px 20px 22px; }
        .preview-archive-card { flex-shrink: 0; display: flex; flex-direction: column; overflow: hidden; border-radius: 14px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .preview-archive-head { flex-shrink: 0; display: flex; align-items: center; gap: 9px; padding: 10px 11px; border-bottom: 1px solid var(--border-soft); background-image: linear-gradient(90deg, var(--accent-soft), transparent); }
        .preview-archive-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .preview-archive-info { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .preview-archive-title { font-size: 12px; font-weight: 700; color: var(--text); white-space: nowrap; }
        .preview-archive-sub { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .preview-archive-ratio { flex-shrink: 0; padding: 3px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 9px; font-weight: 700; white-space: nowrap; }
        .preview-archive-list { display: flex; flex-direction: column; padding: 4px 6px; gap: 1px; }
        .archive-row { height: 27px; flex-shrink: 0; display: flex; align-items: center; gap: 7px; padding: 0 5px; border-radius: 7px; }
        .archive-row:hover { background-color: var(--hover); }
        .archive-icon { width: 21px; height: 21px; border-radius: 6px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .archive-name { min-width: 0; font-size: 10.5px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .archive-size { flex-shrink: 0; font-size: 9.5px; color: var(--muted); white-space: nowrap; }
        .preview-archive-more { min-height: 28px; flex-shrink: 0; display: flex; align-items: center; gap: 6px; padding: 5px 10px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--accent); }
        .preview-archive-more-text { flex: 1; min-width: 0; font-size: 9.5px; line-height: 14px; color: var(--muted); white-space: normal; }
        .preview-archive-empty { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 7px; padding: 22px 14px; color: var(--faint); }
        .preview-archive-empty-text { font-size: 11px; color: var(--muted); }
        .preview-data.is-large .preview-archive-card { width: 100%; border-radius: 16px; }
        .preview-data.is-large .preview-archive-head { padding: 14px 16px; }
        .preview-data.is-large .preview-archive-title { font-size: 14px; }
        .preview-data.is-large .archive-row { height: 32px; }
        .preview-data.is-large .archive-name { font-size: 12px; }
        .preview-data.is-large .preview-archive-list { padding: 8px 10px; gap: 2px; }
        .preview-text-card { flex-shrink: 0; display: flex; flex-direction: column; overflow: hidden; border-radius: 14px; border: 1px solid var(--border-soft); background-color: var(--code-bg); }
        .preview-text-head { height: 32px; flex-shrink: 0; display: flex; align-items: center; gap: 6px; padding: 0 10px; border-bottom: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .preview-text-dot { width: 7px; height: 7px; border-radius: 999px; background-color: var(--accent); box-shadow: 0 0 8px var(--accent); flex-shrink: 0; }
        .preview-text-label { font-size: 10px; font-weight: 700; color: var(--text-2); }
        .preview-text-lines { font-size: 9.5px; color: var(--muted); white-space: nowrap; }
        .preview-code-wrap { padding: 10px 12px; overflow: hidden; }
        .preview-code { font-family: "Cascadia Mono", "Cascadia Code", Consolas, "Courier New", monospace; font-size: 11px; line-height: 17px; color: var(--code-text); white-space: pre; }
        /* Highlighted code lines */
        .code-view { display: flex; flex-direction: column; }
        .code-line { display: flex; align-items: flex-start; min-height: 17px; }
        .code-ln { width: 26px; flex-shrink: 0; padding-right: 9px; text-align: right; font-family: "Cascadia Mono", "Cascadia Code", Consolas, monospace; font-size: 9.5px; line-height: 17px; color: var(--faint); }
        .code-src { flex: 1; min-width: 0; font-family: "Cascadia Mono", "Cascadia Code", Consolas, "Courier New", monospace; font-size: 11px; line-height: 17px; color: var(--code-text); white-space: pre; overflow: hidden; }
        .tok { display: inline; white-space: pre; }
        .tok-keyword { color: var(--tok-keyword); font-weight: 600; }
        .tok-type { color: var(--tok-type); }
        .tok-string { color: var(--tok-string); }
        .tok-comment { color: var(--tok-comment); font-style: italic; }
        .tok-number { color: var(--tok-number); }
        .tok-property { color: var(--tok-property); }
        .tok-function { color: var(--tok-function); }
        .tok-operator { color: var(--tok-operator); }
        .preview-data.is-large .code-line { min-height: 20px; }
        .preview-data.is-large .code-ln { width: 32px; font-size: 10.5px; line-height: 20px; }
        .preview-data.is-large .code-src { font-size: 12px; line-height: 20px; white-space: pre-wrap; word-break: break-word; overflow: visible; }
        .preview-data.is-large .tok { white-space: pre-wrap; }
        /* Rich Markdown preview */
        .preview-md { padding: 12px 13px; display: flex; flex-direction: column; gap: 8px; font-size: 11.5px; line-height: 18px; color: var(--text-2); overflow: hidden; }
        .preview-md-h { display: block; font-weight: 800; color: var(--text); line-height: 1.35; margin-top: 2px; }
        .preview-md-h.md-h1 { font-size: 17px; letter-spacing: -0.2px; padding-bottom: 6px; border-bottom: 1px solid var(--border-soft); }
        .preview-md-h.md-h2 { font-size: 14px; color: var(--accent); }
        .preview-md-h.md-h3 { font-size: 12.5px; }
        .preview-md-h.md-h4, .preview-md-h.md-h5, .preview-md-h.md-h6 { font-size: 11.5px; color: var(--text-2); }
        .preview-md-p { display: block; white-space: pre-wrap; word-break: break-word; }
        .preview-md-quote { border-left: 2px solid var(--accent); padding: 5px 10px; background-color: var(--accent-soft); border-radius: 0 8px 8px 0; color: var(--text-2); font-style: italic; white-space: pre-wrap; word-break: break-word; }
        .preview-md-li { display: flex; align-items: flex-start; gap: 7px; }
        .preview-md-marker { width: 16px; flex-shrink: 0; color: var(--accent); font-weight: 700; font-size: 11px; line-height: 18px; text-align: right; white-space: nowrap; }
        .preview-md-li-body { flex: 1; min-width: 0; white-space: pre-wrap; word-break: break-word; }
        .preview-md-li.is-checked .preview-md-li-body { color: var(--muted); }
        .preview-md-rule { height: 1px; flex-shrink: 0; margin: 3px 0; background-color: var(--border); }
        .preview-md-tr { display: flex; align-items: stretch; border-bottom: 1px solid var(--border-soft); }
        .preview-md-tr.is-head { background-color: var(--glass-2); border-radius: 7px; font-weight: 700; color: var(--text); }
        .preview-md-td { flex: 1 1 0; min-width: 0; padding: 4px 7px; white-space: pre-wrap; word-break: break-word; font-size: 10.5px; line-height: 16px; }
        .preview-md-pre { border: 1px solid var(--border-soft); border-radius: 10px; background-color: var(--glass-1); overflow: hidden; }
        .preview-md-code-head { display: flex; align-items: center; gap: 6px; padding: 5px 9px; border-bottom: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .preview-md-code-lang { font-size: 9px; font-weight: 800; letter-spacing: 0.7px; color: var(--accent); }
        .preview-md-code-tag { font-size: 8.5px; color: var(--faint); }
        .preview-md-code-more { padding: 4px 9px; border-top: 1px solid var(--border-soft); font-size: 9.5px; color: var(--muted); }
        .preview-md-pre .code-view { padding: 8px 10px; }
        .preview-md-pre .code-line { min-height: 16px; }
        .preview-md-pre .code-ln { width: 20px; padding-right: 7px; font-size: 9px; line-height: 16px; }
        .preview-md-pre .code-src { font-size: 10.5px; line-height: 16px; }
        .md-run { display: inline; white-space: pre-wrap; }
        .md-bold { font-weight: 800; color: var(--text); }
        .md-italic { font-style: italic; }
        .md-strike { text-decoration: line-through; color: var(--muted); }
        .md-code { font-family: "Cascadia Mono", "Cascadia Code", Consolas, monospace; font-size: 10px; padding: 1px 4px; border-radius: 5px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--accent); }
        .md-link { color: var(--accent-2); text-decoration: underline; }
        .preview-md-empty { padding: 18px 8px; text-align: center; color: var(--faint); }
        .preview-data.is-large .preview-md { padding: 18px 22px; gap: 11px; font-size: 13px; line-height: 21px; }
        .preview-data.is-large .preview-md-h.md-h1 { font-size: 24px; }
        .preview-data.is-large .preview-md-h.md-h2 { font-size: 18px; }
        .preview-data.is-large .preview-md-h.md-h3 { font-size: 15px; }
        .preview-data.is-large .preview-md-h.md-h4, .preview-data.is-large .preview-md-h.md-h5, .preview-data.is-large .preview-md-h.md-h6 { font-size: 13px; }
        .preview-data.is-large .preview-md-marker { width: 20px; font-size: 13px; line-height: 21px; }
        .preview-data.is-large .preview-md-td { padding: 6px 10px; font-size: 12px; line-height: 19px; }
        .preview-data.is-large .md-code { font-size: 11px; }
        .preview-data.is-large .preview-md-pre .code-line { min-height: 18px; }
        .preview-data.is-large .preview-md-pre .code-ln { width: 26px; font-size: 10px; line-height: 18px; }
        .preview-data.is-large .preview-md-pre .code-src { font-size: 11.5px; line-height: 18px; }
        .preview-text-fade { height: 30px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .preview-text-more { font-size: 9.5px; font-weight: 700; color: var(--accent); }
        .preview-folder-hero {
            height: 188px; flex-shrink: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 10px;
            border-radius: 14px; border: 1px solid var(--border-soft);
            background-image: radial-gradient(circle at 50% 30%, var(--accent-soft), transparent 65%), linear-gradient(135deg, var(--glass-1), var(--glass-2));
        }
        .preview-folder-tile { width: 96px; height: 96px; border-radius: 28px; display: flex; align-items: center; justify-content: center; border: 1px solid var(--accent-border); background-image: linear-gradient(145deg, var(--accent-soft), var(--glass-2)); color: var(--accent); box-shadow: 0 18px 40px rgba(0, 0, 0, 0.24); }
        .preview-folder-sub { font-size: 11px; font-weight: 600; color: var(--text-2); }
        .preview-identity-wrap { display: flex; flex-direction: column; gap: 10px; }
        .preview-identity { display: flex; align-items: center; gap: 10px; min-width: 0; }
        .preview-file-tile { width: 42px; height: 42px; border-radius: 13px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .preview-identity-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .preview-name { font-size: 14px; line-height: 19px; font-weight: 700; color: var(--text); white-space: normal; word-break: break-all; }
        .preview-type { font-size: 10.5px; color: var(--muted); }
        .preview-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; }
        .preview-open-btn { flex: 1; min-width: 68px; height: 34px; padding: 0 8px; }
        .preview-quick-btn { height: 34px; padding: 0 10px; }
        .preview-copy-text-btn { height: 26px; padding: 0 9px; font-size: 10px; }
        .preview-copy-btn { width: 34px; height: 34px; border: 1px solid var(--border); background-color: var(--glass-1); }
        .preview-meta { display: flex; flex-direction: column; gap: 7px; padding-top: 12px; border-top: 1px solid var(--border-soft); }
        .preview-meta-title { margin-bottom: 2px; font-size: 10px; font-weight: 800; color: var(--faint); letter-spacing: 0.8px; }
        .kv { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; min-height: 16px; }
        .kv-key { flex-shrink: 0; font-size: 11px; color: var(--muted); line-height: 17px; }
        .kv-val { max-width: 210px; font-size: 11px; line-height: 17px; color: var(--text-2); text-align: right; white-space: normal; word-break: break-all; }
        .kv-val.mono { font-family: "Cascadia Mono", Consolas, monospace; font-size: 10px; line-height: 16px; }
        .kv-val.small { font-size: 10px; line-height: 16px; }
        .preview-state-card, .preview-empty { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 8px; padding: 22px 18px; text-align: center; }
        .preview-state-icon { width: 58px; height: 58px; margin-bottom: 6px; border-radius: 20px; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .preview-state-title, .preview-empty-title { font-size: 14px; font-weight: 700; color: var(--text); }
        .preview-state-text, .preview-empty-text { max-width: 250px; font-size: 11.5px; line-height: 18px; color: var(--muted); white-space: normal; word-break: break-all; }
        .preview-empty-orb { width: 68px; height: 68px; margin-bottom: 8px; border-radius: 24px; display: flex; align-items: center; justify-content: center; border: 1px solid var(--border); background-image: radial-gradient(circle at 35% 25%, var(--accent-soft), transparent 70%); color: var(--accent); }

        /* ---------- Status bar ---------- */
        .statusbar { height: 34px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 0 4px; overflow: hidden; }
        .status-left { flex: 1; min-width: 0; display: flex; align-items: center; gap: 6px; overflow: hidden; white-space: nowrap; }
        .status-middle, .status-right { flex-shrink: 0; display: flex; align-items: center; gap: 6px; white-space: nowrap; }
        .status-strong { font-size: 11px; font-weight: 700; color: var(--text-2); white-space: nowrap; }
        .status-text, .status-hint { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .status-selected { font-size: 10.5px; font-weight: 600; color: var(--accent); white-space: nowrap; }
        .status-dot { width: 3px; height: 3px; border-radius: 999px; background-color: var(--faint); flex-shrink: 0; }
        .clip-chip { height: 26px; display: flex; align-items: center; gap: 6px; padding: 0 4px 0 9px; border-radius: 9px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); flex-shrink: 0; }
        .clip-text { max-width: 150px; font-size: 10.5px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .clip-kbd { margin: 0 5px 0 2px; font-size: 9.5px; color: var(--muted); }
        .clip-clear-btn { width: 20px; height: 20px; border-radius: 6px; }
        .undo-chip { cursor: pointer; }
        .undo-chip:hover { background-color: var(--accent-border); }
        .redo-chip { cursor: pointer; border-color: var(--border-soft); background-color: var(--glass-1); color: var(--text-2); }
        .redo-chip:hover { border-color: var(--accent-border); background-color: var(--accent-soft); }
        .task-chip { max-width: 440px; height: 28px; display: flex; align-items: center; gap: 7px; padding: 0 4px 0 9px; border-radius: 10px; border: 1px solid var(--accent-border); background-color: var(--glass-1); flex-shrink: 0; cursor: pointer; }
        .task-chip:hover { border-color: var(--accent); }
        .task-chip.is-paused { border-color: rgba(255, 196, 92, 0.38); background-color: rgba(255, 196, 92, 0.08); }
        .task-chip.is-queued { border-color: var(--border-soft); }
        .task-chip.is-queued .task-label { color: var(--text-2); }
        .task-spinner { width: 11px; height: 11px; border-radius: 999px; border: 2px solid var(--accent-border); border-top-color: var(--accent); flex-shrink: 0; animation: awaf-spin 1.1s linear infinite; }
        .task-paused-icon { width: 18px; height: 18px; border-radius: 999px; display: flex; align-items: center; justify-content: center; background-color: rgba(255, 196, 92, 0.16); color: var(--warning); flex-shrink: 0; }
        .task-queued-dot { width: 9px; height: 9px; margin: 0 2px; border-radius: 999px; border: 2px solid var(--muted); flex-shrink: 0; }
        .task-label { font-size: 10.5px; font-weight: 700; color: var(--text); white-space: nowrap; }
        .task-detail { max-width: 130px; font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .task-track { width: 70px; height: 4px; flex-shrink: 0; border-radius: 999px; background-color: var(--glass-2); overflow: hidden; }
        .task-track.is-paused .task-fill { background-color: var(--warning); }
        .task-fill { height: 100%; border-radius: 999px; background-color: var(--accent); }
        .task-pause { width: 20px; height: 20px; border-radius: 6px; }
        .task-resume { color: var(--warning); border-color: rgba(255, 196, 92, 0.32); background-color: rgba(255, 196, 92, 0.10); }
        .task-cancel { width: 20px; height: 20px; border-radius: 6px; }
        .task-more { margin-right: 2px; font-size: 10px; font-weight: 600; color: var(--muted); white-space: nowrap; }
        .task-center-btn { height: 26px; padding: 0 8px; gap: 5px; border-radius: 9px; font-size: 10px; font-weight: 600; color: var(--text-2); border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-shrink: 0; }
        .task-center-btn:hover { border-color: var(--accent-border); color: var(--accent); background-color: var(--accent-soft); }
        .task-center-btn.has-active { border-color: var(--accent-border); color: var(--accent); background-color: var(--accent-soft); }
        .history-btn { height: 26px; padding: 0 8px; gap: 5px; border-radius: 9px; font-size: 10px; font-weight: 600; color: var(--text-2); border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-shrink: 0; }
        .history-btn:hover { border-color: var(--accent-border); color: var(--accent); background-color: var(--accent-soft); }
        .history-btn.has-active { border-color: var(--accent-border); color: var(--accent); background-color: var(--accent-soft); }
        .watch-chip { height: 26px; display: flex; align-items: center; gap: 5px; padding: 0 8px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-shrink: 0; }
        .watch-dot { width: 6px; height: 6px; border-radius: 999px; background-color: var(--success); box-shadow: 0 0 8px var(--success); flex-shrink: 0; }
        .watch-text { font-size: 10px; font-weight: 600; color: var(--muted); white-space: nowrap; }

        /* ---------- Home ---------- */
        .home-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; padding: 0 2px 4px 2px; }
        .home { display: flex; flex-direction: column; gap: 14px; padding: 2px 2px 14px 2px; }
        .home-hero {
            position: relative; min-height: 214px; flex-shrink: 0; display: flex; align-items: center; padding: 26px 30px; overflow: hidden;
            border-radius: 22px; border: 1px solid var(--border); background-color: var(--panel);
            background-image: radial-gradient(circle at 82% 30%, var(--accent-soft), transparent 45%), linear-gradient(125deg, var(--hero-a), var(--hero-b) 55%, var(--hero-c));
            box-shadow: var(--shadow); backdrop-filter: blur(24px) saturate(145%);
        }
        .hero-visual { position: absolute; right: 14px; top: 0; bottom: 0; width: 310px; pointer-events: none; z-index: 1; }
        .hero-glow { position: absolute; left: 10px; top: 2px; width: 290px; height: 210px; border-radius: 999px; background-image: radial-gradient(closest-side, var(--accent-soft), rgba(104, 184, 255, 0.12) 48%, transparent); }
        .orbit-canvas { position: absolute; left: -14px; top: -4px; width: 340px; height: 224px; pointer-events: none; }
        .hero-icon { position: absolute; left: 81px; top: 35px; width: 148px; height: 148px; border-radius: 36px; border: 1px solid var(--accent-border); box-shadow: 0 24px 48px rgba(0, 0, 0, 0.38); }
        .hero-chip { position: absolute; height: 30px; display: flex; align-items: center; gap: 6px; padding: 0 11px; border-radius: 999px; border: 1px solid var(--border); background-color: var(--panel-solid); box-shadow: 0 12px 26px rgba(0, 0, 0, 0.24); white-space: nowrap; }
        .hero-chip-text { font-size: 10px; font-weight: 700; color: var(--text-2); white-space: nowrap; }
        .hero-chip-a { right: 2px; top: 20px; }
        .hero-chip-b { left: 0; bottom: 24px; }
        .hero-chip-dot { width: 6px; height: 6px; border-radius: 999px; background-color: var(--success); box-shadow: 0 0 8px var(--success); flex-shrink: 0; }
        .hero-chip-glyph { width: 18px; height: 18px; border-radius: 999px; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); color: var(--accent); flex-shrink: 0; }
        .app.theme-light .hero-chip, .app-scope.theme-light .hero-chip { box-shadow: 0 10px 22px rgba(24, 62, 70, 0.14); }
        .app.theme-light .hero-icon, .app-scope.theme-light .hero-icon { box-shadow: 0 22px 44px rgba(24, 62, 70, 0.26); border-color: rgba(255, 255, 255, 0.65); }
        .hero-copy { position: relative; z-index: 2; width: 64%; min-width: 0; display: flex; flex-direction: column; gap: 10px; }
        .hero-eyebrow { display: flex; align-items: center; gap: 7px; }
        .hero-dot { width: 6px; height: 6px; border-radius: 999px; background-color: var(--accent); box-shadow: 0 0 12px var(--accent); flex-shrink: 0; }
        .hero-eyebrow-text { font-size: 10px; font-weight: 800; letter-spacing: 1.5px; color: var(--accent); }
        .hero-title { font-size: 34px; line-height: 42px; font-weight: 800; letter-spacing: -0.6px; color: var(--text); white-space: normal; }
        .hero-sub { max-width: 620px; font-size: 12.5px; line-height: 21px; color: var(--text-2); white-space: normal; }
        .hero-actions { display: flex; align-items: center; gap: 8px; margin-top: 6px; flex-wrap: wrap; }
        .hero-btn { height: 36px; padding: 0 14px; border-radius: 11px; font-size: 12px; }
        .hero-kbd-hint { display: flex; align-items: center; gap: 6px; margin-left: 6px; font-size: 10.5px; color: var(--muted); }
        .home-stats { flex-shrink: 0; display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px; }
        .stat { min-width: 0; display: flex; align-items: center; gap: 11px; padding: 12px 13px; border-radius: 16px; border: 1px solid var(--border); background-color: var(--panel); box-shadow: 0 8px 28px rgba(0, 0, 0, 0.12); }
        .stat-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .stat-body { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .stat-line { display: flex; align-items: baseline; gap: 6px; min-width: 0; }
        .stat-value { font-size: 20px; line-height: 24px; font-weight: 800; color: var(--text); flex-shrink: 0; }
        .stat-label { font-size: 11px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .stat-hint { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .home-columns { display: grid; grid-template-columns: minmax(0, 1.15fr) minmax(0, 0.85fr); gap: 12px; align-items: start; }
        .home-col { min-width: 0; display: flex; flex-direction: column; gap: 12px; }
        .home-card { display: flex; flex-direction: column; padding: 14px 16px 15px 16px; border-radius: 18px; border: 1px solid var(--border); background-color: var(--panel); box-shadow: 0 10px 34px rgba(0, 0, 0, 0.12); }
        .home-card-head { display: flex; align-items: center; gap: 8px; margin-bottom: 11px; }
        .home-card-title-wrap { min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .home-card-title { font-size: 13.5px; font-weight: 700; color: var(--text); }
        .home-card-sub { font-size: 8.5px; font-weight: 800; letter-spacing: 0.9px; color: var(--faint); }
        .card-action { width: 28px; height: 28px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .home-quick-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 7px; }
        .home-quick-wrap { display: flex; flex-direction: column; }
        .home-quick-more { padding: 7px 4px 0 4px; font-size: 10px; color: var(--muted); white-space: normal; }
        .quick-card { display: flex; align-items: center; gap: 9px; padding: 9px 10px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text); cursor: pointer; text-align: left; }
        .quick-card:hover { border-color: var(--accent-border); background-color: var(--glass-2); }
        .quick-card-icon { width: 36px; height: 36px; border-radius: 11px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .quick-card-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .quick-card-name { font-size: 12px; font-weight: 700; color: var(--text); white-space: nowrap; }
        .quick-card-path { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .quick-card-arrow { color: var(--faint); flex-shrink: 0; }
        .home-list { display: flex; flex-direction: column; gap: 2px; }
        .recent-row { height: 44px; display: flex; align-items: center; gap: 9px; padding: 0 6px; border-radius: 11px; cursor: pointer; }
        .recent-row:hover { background-color: var(--hover); }
        .recent-icon { width: 30px; height: 30px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .recent-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .recent-name { font-size: 12px; font-weight: 600; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .recent-path { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .recent-arrow { color: var(--faint); flex-shrink: 0; }
        .home-empty { display: flex; align-items: center; gap: 11px; padding: 8px 4px 4px 4px; }
        .home-empty-icon { width: 44px; height: 44px; border-radius: 14px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .home-empty-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .home-empty-title { font-size: 12px; font-weight: 700; color: var(--text); }
        .home-empty-sub { font-size: 11px; line-height: 17px; color: var(--muted); white-space: normal; }
        .home-drive { display: flex; flex-direction: column; gap: 9px; padding: 9px 8px; border-radius: 12px; border: 1px solid transparent; cursor: pointer; }
        .home-drive:hover { background-color: var(--hover); border-color: var(--border-soft); }
        .home-drive-top { display: flex; align-items: center; gap: 9px; }
        .home-drive-icon { width: 32px; height: 32px; border-radius: 10px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); border: 1px solid var(--border-soft); color: var(--text-2); }
        .home-drive-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .home-drive-name { font-size: 12px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .home-drive-cap { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .home-drive-pct { font-size: 11px; font-weight: 700; color: var(--text-2); flex-shrink: 0; }
        .home-tips { display: flex; flex-direction: column; gap: 7px; }
        .tip-row { min-height: 28px; display: flex; align-items: center; gap: 9px; }
        .tip-keys { min-width: 72px; flex-shrink: 0; padding: 3px 7px; border-radius: 8px; border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text-2); font-size: 10px; font-weight: 700; text-align: center; white-space: nowrap; }
        .tip-text { font-size: 11px; line-height: 17px; color: var(--text-2); white-space: normal; }
        .home-pinned-row { display: flex; align-items: center; gap: 7px; flex-wrap: wrap; }
        .home-pin-chip { height: 30px; display: flex; align-items: center; gap: 6px; padding: 0 10px; border-radius: 10px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); cursor: pointer; }
        .home-pin-chip:hover { border-color: var(--accent-border); color: var(--text); background-color: var(--glass-2); }
        .home-github { margin-top: 12px; display: flex; align-items: center; gap: 12px; padding: 13px 16px; border-radius: 16px; border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-wrap: wrap; }
        .home-github-icon { width: 34px; height: 34px; border-radius: 11px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; color: var(--accent); background-color: var(--accent-soft); border: 1px solid var(--accent-border); }
        .home-github-text { flex: 1; min-width: 220px; display: flex; flex-direction: column; gap: 3px; }
        .home-github-title { font-size: 12px; font-weight: 700; color: var(--text); }
        .home-github-sub { font-size: 10.5px; line-height: 16px; color: var(--muted); white-space: normal; }
        .home-github-actions { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
        .home-pin-icon { color: var(--accent); flex-shrink: 0; }
        .home-pin-name { font-size: 11px; font-weight: 600; white-space: nowrap; }

        /* ---------- Overlay shared + toast ---------- */
        .cmdk-backdrop, .ql-backdrop, .ctx-backdrop, .modal-backdrop, .settings-backdrop { position: fixed; left: 0; top: 0; right: 0; bottom: 0; }
        .toast-layer { position: fixed; left: 0; right: 0; bottom: 46px; display: flex; justify-content: center; pointer-events: none; }
        .toast { pointer-events: auto; max-width: 680px; min-height: 42px; display: flex; align-items: center; gap: 9px; padding: 7px 8px 7px 13px; border-radius: 14px; border: 1px solid var(--border-strong); background-color: var(--toast-bg); box-shadow: 0 18px 50px rgba(0, 0, 0, 0.42); color: var(--text); }
        .toast-icon { flex-shrink: 0; }
        .toast.tone-success .toast-icon { color: var(--success); }
        .toast.tone-warning .toast-icon { color: var(--warning); }
        .toast.tone-error .toast-icon { color: var(--danger); }
        .toast.tone-info .toast-icon { color: var(--accent); }
        .toast-text { font-size: 12px; font-weight: 500; line-height: 17px; color: var(--text); white-space: normal; word-break: break-all; }
        .toast-action-btn { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .toast-close { width: 26px; height: 26px; border-radius: 8px; flex-shrink: 0; }

        /* ---------- Command palette ---------- */
        .cmdk-backdrop { display: flex; align-items: flex-start; justify-content: center; padding-top: 9vh; background-color: rgba(2, 8, 12, 0.58); backdrop-filter: blur(12px); }
        .cmdk-panel { width: 680px; max-width: 90vw; max-height: 620px; display: flex; flex-direction: column; overflow: hidden; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 28px 90px rgba(0, 0, 0, 0.55); }
        .cmdk-head { height: 58px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 0 14px 0 18px; border-bottom: 1px solid var(--border-soft); }
        .cmdk-search-icon { color: var(--accent); flex-shrink: 0; }
        .cmdk-input { flex: 1; min-width: 0; height: 46px; padding: 0; border: none; border-radius: 0; background-color: transparent; color: var(--text); font-size: 15px; box-shadow: none; }
        .cmdk-list { flex: 1; min-height: 0; max-height: 416px; overflow-y: auto; display: flex; flex-direction: column; gap: 2px; padding: 8px; }
        .cmdk-item { min-height: 48px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 6px 10px; border-radius: 12px; border: 1px solid transparent; cursor: pointer; }
        .cmdk-item.is-active { background-image: linear-gradient(90deg, var(--accent-soft), var(--glass-1)); border-color: var(--accent-border); }
        .cmdk-icon { width: 30px; height: 30px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--text-2); }
        .cmdk-item.is-active .cmdk-icon { background-color: var(--accent); color: var(--accent-ink); }
        .cmdk-item-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .cmdk-item-title { font-size: 12.5px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .cmdk-item-sub { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .cmdk-item-cat { flex-shrink: 0; padding: 3px 7px; border-radius: 6px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--faint); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .cmdk-shortcut { flex-shrink: 0; padding: 3px 7px; border-radius: 7px; border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text-2); font-size: 10px; font-weight: 700; white-space: nowrap; }
        .cmdk-foot { height: 38px; flex-shrink: 0; display: flex; align-items: center; gap: 14px; padding: 0 16px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .cmdk-foot-hint { display: flex; align-items: center; gap: 5px; font-size: 10px; color: var(--muted); white-space: nowrap; }
        .cmdk-foot-count { font-size: 10px; font-weight: 600; color: var(--faint); white-space: nowrap; }
        .cmdk-empty { display: flex; flex-direction: column; align-items: center; gap: 7px; padding: 38px 20px; text-align: center; }
        .cmdk-empty-icon { color: var(--faint); margin-bottom: 4px; }
        .cmdk-empty-title { font-size: 13px; font-weight: 700; color: var(--text-2); }
        .cmdk-empty-sub { font-size: 11px; color: var(--muted); white-space: normal; }

        /* ---------- Quick Look ---------- */
        .ql-backdrop { display: flex; align-items: center; justify-content: center; background-color: rgba(2, 7, 11, 0.66); backdrop-filter: blur(14px); }
        .ql-window { width: 960px; max-width: 88vw; height: 720px; max-height: 86vh; display: flex; flex-direction: column; overflow: hidden; border-radius: 22px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 34px 110px rgba(0, 0, 0, 0.62); }
        .ql-head { min-height: 62px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 0 12px 0 16px; border-bottom: 1px solid var(--border-soft); }
        .ql-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .ql-head-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .ql-title { font-size: 13px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ql-meta { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ql-head-actions { display: flex; align-items: center; gap: 6px; flex-shrink: 0; }
        .ql-zoom { display: flex; align-items: center; gap: 4px; flex-shrink: 0; }
        .ql-zoom-btn { width: 26px; height: 26px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .ql-zoom-chip { min-width: 46px; height: 26px; padding: 0 8px; display: flex; align-items: center; justify-content: center; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 10.5px; font-weight: 700; font-variant-numeric: tabular-nums; white-space: nowrap; }
        .ql-zoom-reset { height: 26px; padding: 0 9px; border-radius: 999px; font-size: 10px; }
        .ql-action { height: 30px; }
        .ql-copy-text { padding: 0 10px; }
        .ql-copy-path { width: 30px; height: 30px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .ql-open { height: 30px; }
        .ql-close { width: 30px; height: 30px; border-radius: 9px; }
        .ql-body { flex: 1; min-height: 0; display: flex; flex-direction: column; overflow: hidden; background-color: var(--ql-bg); }
        .ql-loading, .ql-centered { align-items: center; justify-content: center; }
        .ql-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; align-items: center; padding: 22px; }
        .ql-scroll .preview-data.is-large { width: 780px; max-width: 100%; flex-shrink: 0; gap: 0; padding: 0; }
        .preview-data.is-large .preview-media { height: 524px; border-radius: 18px; }
        .preview-data.is-large .preview-text-card { width: 100%; border-radius: 16px; }
        .preview-data.is-large .preview-code-wrap { padding: 16px 18px; overflow: visible; }
        .preview-data.is-large .preview-code { font-size: 12.5px; line-height: 21px; white-space: pre-wrap; word-break: break-word; }
        .preview-data.is-large .preview-folder-hero { height: 360px; border-radius: 20px; }
        .ql-foot { height: 44px; flex-shrink: 0; display: flex; align-items: center; gap: 5px; padding: 0 12px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .ql-nav { width: 28px; height: 28px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .ql-counter { margin-left: 5px; font-size: 11px; font-weight: 700; color: var(--text-2); white-space: nowrap; }
        .ql-hints { display: flex; align-items: center; gap: 6px; min-width: 0; overflow: hidden; font-size: 10px; color: var(--muted); white-space: nowrap; }

        /* ---------- Context menu ---------- */
        .ctx-backdrop { background-color: transparent; }
        .ctx-menu {
            position: fixed; width: 286px; max-height: calc(100vh - 16px); overflow-y: auto;
            display: flex; flex-direction: column; gap: 1px; padding: 6px;
            border-radius: 16px; border: 1px solid var(--border-strong); background-color: var(--panel-solid);
            box-shadow: 0 24px 70px rgba(0, 0, 0, 0.55);
        }
        .ctx-head { display: flex; align-items: center; gap: 10px; padding: 8px 8px 9px 8px; margin-bottom: 2px; border-bottom: 1px solid var(--border-soft); }
        .ctx-head-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .ctx-head-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .ctx-title { font-size: 12.5px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ctx-sub { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ctx-quick { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 3px; padding: 3px 2px 6px 2px; }
        .ctx-quick-btn { display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 4px; padding: 7px 2px 6px 2px; border-radius: 10px; border: 1px solid transparent; background-color: transparent; color: var(--text-2); cursor: pointer; }
        .ctx-quick-btn:hover { background-color: var(--glass-2); color: var(--text); border-color: var(--border-soft); }
        .ctx-quick-btn.danger:hover { color: var(--danger); background-color: var(--glass-2); }
        .ctx-quick-btn.disabled { opacity: 0.35; }
        .ctx-quick-icon { width: 30px; height: 30px; border-radius: 9px; display: flex; align-items: center; justify-content: center; background-color: var(--glass-1); border: 1px solid var(--border-soft); }
        .ctx-quick-btn:hover .ctx-quick-icon { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .ctx-quick-btn.danger:hover .ctx-quick-icon { color: var(--danger); border-color: var(--border-strong); }
        .ctx-quick-label { font-size: 9.5px; font-weight: 600; white-space: nowrap; }
        .ctx-item { min-height: 32px; flex-shrink: 0; display: flex; align-items: center; gap: 8px; padding: 0 8px; border-radius: 9px; border: 1px solid transparent; cursor: pointer; }
        .ctx-item:hover { background-color: var(--accent-soft); border-color: var(--accent-border); }
        .ctx-item.danger { color: var(--danger); }
        .ctx-item.danger .ctx-icon { color: var(--danger); }
        .ctx-item.danger:hover { background-color: var(--glass-2); border-color: var(--border-strong); }
        .ctx-item.disabled { opacity: 0.36; cursor: default; }
        .ctx-item.disabled:hover { background-color: transparent; border-color: transparent; }
        .ctx-icon { width: 16px; height: 16px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; color: var(--text-2); }
        .ctx-item:hover .ctx-icon { color: var(--accent); }
        .ctx-item.danger:hover .ctx-icon { color: var(--danger); }
        .ctx-label { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 500; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ctx-hint { flex-shrink: 0; font-size: 9.5px; color: var(--faint); white-space: nowrap; }
        .ctx-sep { height: 1px; flex-shrink: 0; margin: 4px 6px; background-color: var(--border-soft); }
        .ctx-section { padding: 5px 8px 3px 8px; font-size: 9.5px; font-weight: 700; color: var(--faint); letter-spacing: 0.6px; }

        /* ---------- Modal dialogs ---------- */
        .modal-backdrop { display: flex; align-items: center; justify-content: center; padding: 24px; background-color: rgba(2, 8, 12, 0.60); backdrop-filter: blur(10px); }
        .modal { width: 460px; max-width: 92vw; max-height: 88vh; overflow-y: auto; display: flex; flex-direction: column; gap: 14px; padding: 20px; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 34px 100px rgba(0, 0, 0, 0.60); }
        .modal.modal-wide { width: 660px; }
        .modal-inner { display: flex; flex-direction: column; gap: 14px; }
        .modal-head { display: flex; align-items: flex-start; gap: 12px; }
        .modal-head-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 5px; }
        .modal-icon { width: 42px; height: 42px; border-radius: 13px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .modal-icon.big { width: 50px; height: 50px; border-radius: 16px; }
        .modal-title { font-size: 17px; line-height: 23px; font-weight: 800; color: var(--text); }
        .modal-message { font-size: 12px; line-height: 19px; color: var(--text-2); white-space: normal; word-break: break-word; }
        .modal-input { width: 100%; height: 40px; padding: 0 12px; border-radius: 11px; border: 1px solid var(--accent-border); background-color: var(--glass-1); color: var(--text); font-size: 13px; }
        .modal-actions { display: flex; align-items: center; justify-content: flex-end; gap: 8px; margin-top: 6px; flex-wrap: wrap; }
        .prop-name { word-break: break-all; }
        .prop-grid { display: flex; flex-direction: column; gap: 1px; overflow: hidden; border-radius: 14px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .prop-row { display: flex; align-items: flex-start; gap: 14px; padding: 9px 12px; border-bottom: 1px solid var(--border-soft); }
        .prop-key { width: 76px; flex-shrink: 0; font-size: 11px; line-height: 18px; color: var(--muted); }
        .prop-val { flex: 1; min-width: 0; font-size: 11.5px; line-height: 18px; color: var(--text); white-space: normal; word-break: break-all; }
        .prop-val.mono { font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; }
        .prop-hash { display: flex; flex-direction: column; gap: 5px; padding: 11px 12px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .prop-hash-label { font-size: 9.5px; font-weight: 800; letter-spacing: 0.8px; color: var(--faint); }
        .prop-hash-value { font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; line-height: 17px; color: var(--text-2); white-space: normal; word-break: break-all; }
        .prop-hash-value.muted { font-family: inherit; font-size: 11px; color: var(--muted); }
        .shortcut-list { max-height: 420px; overflow-y: auto; display: flex; flex-direction: column; gap: 2px; padding: 4px 2px; }
        .shortcut-row { min-height: 36px; display: flex; align-items: center; gap: 12px; padding: 4px 8px; border-radius: 9px; }
        .shortcut-row:hover { background-color: var(--hover); }
        .shortcut-keys { width: 212px; flex-shrink: 0; padding: 4px 9px; border-radius: 8px; border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text-2); font-family: "Cascadia Mono", Consolas, "Microsoft YaHei UI", monospace; font-size: 10.5px; font-weight: 600; line-height: 15px; text-align: center; white-space: normal; }
        .shortcut-desc { flex: 1; min-width: 0; font-size: 11.5px; line-height: 17px; color: var(--text-2); white-space: normal; }
        .about-hero { display: flex; align-items: center; gap: 14px; }
        .about-logo { border-radius: 22px; flex-shrink: 0; }
        .about-hero-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 4px; }
        .about-title-row { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
        .about-title { font-size: 26px; line-height: 32px; font-weight: 800; letter-spacing: -0.4px; color: var(--text); }
        .about-version { padding: 3px 8px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 10px; font-weight: 700; white-space: nowrap; }
        .about-tagline { font-size: 12.5px; font-weight: 600; color: var(--text-2); }
        .about-sub { font-size: 11.5px; line-height: 17px; color: var(--muted); white-space: normal; }
        .about-chips { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
        .about-chip { padding: 4px 9px; border-radius: 999px; border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text-2); font-size: 10px; font-weight: 600; white-space: nowrap; }
        .about-features { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
        .about-feature { display: flex; align-items: flex-start; gap: 9px; padding: 10px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .about-feature-icon { width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .about-feature-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .about-feature-title { font-size: 11.5px; font-weight: 700; color: var(--text); }
        .about-feature-sub { font-size: 10.5px; line-height: 16px; color: var(--muted); white-space: normal; }
        .about-note { padding: 10px 12px; border-radius: 11px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); font-size: 10.5px; line-height: 17px; white-space: normal; }

        /* ---------- Settings sheet ---------- */
        .settings-backdrop { background-color: rgba(2, 8, 12, 0.52); backdrop-filter: blur(8px); }
        .settings-drawer { position: absolute; right: 0; top: 0; bottom: 0; width: 486px; max-width: 92vw; display: flex; flex-direction: column; border-left: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: -24px 0 80px rgba(0, 0, 0, 0.48); }
        .settings-head { height: 66px; flex-shrink: 0; display: flex; align-items: center; gap: 11px; padding: 0 14px 0 20px; border-bottom: 1px solid var(--border-soft); }
        .settings-head-icon { width: 36px; height: 36px; border-radius: 11px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .settings-head-text { display: flex; flex-direction: column; gap: 2px; }
        .settings-title { font-size: 16px; line-height: 20px; font-weight: 800; color: var(--text); }
        .settings-tag { font-size: 8.5px; font-weight: 800; letter-spacing: 1.2px; color: var(--faint); }
        .settings-close { width: 30px; height: 30px; border-radius: 9px; }
        .settings-scroll { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: column; gap: 12px; padding: 16px 18px 18px 18px; }
        .set-section { flex-shrink: 0; display: flex; flex-direction: column; gap: 1px; padding: 13px 14px 8px 14px; border-radius: 16px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .set-section-head { display: flex; align-items: baseline; gap: 8px; padding: 0 2px 8px 2px; }
        .set-section-title { font-size: 12.5px; font-weight: 800; color: var(--text); }
        .set-section-tag { font-size: 8.5px; font-weight: 800; letter-spacing: 1px; color: var(--faint); }
        .set-row { min-height: 52px; display: flex; align-items: center; gap: 10px; padding: 8px 2px; border-top: 1px solid var(--border-soft); }
        .set-row.vertical { flex-direction: column; align-items: stretch; gap: 9px; }
        .set-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .set-title { font-size: 12px; font-weight: 700; color: var(--text); }
        .set-desc { font-size: 10.5px; line-height: 16px; color: var(--muted); white-space: normal; }
        .settings-seg { padding: 3px; border-radius: 11px; background-color: var(--glass-2); }
        .settings-view-seg { width: 100%; flex-wrap: wrap; gap: 3px; }
        .settings-view-seg .seg-opt { flex: 1 1 30%; justify-content: center; min-width: 0; padding: 0 6px; }
        .accent-row { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; }
        .accent-swatch { height: 34px; display: flex; align-items: center; justify-content: center; gap: 6px; padding: 0 6px; border-radius: 10px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 10.5px; font-weight: 600; cursor: pointer; white-space: nowrap; }
        .accent-swatch:hover { border-color: var(--border-strong); color: var(--text); }
        .accent-swatch.is-active { border-color: var(--accent-border); background-color: var(--accent-soft); color: var(--text); }
        .accent-dot { width: 12px; height: 12px; border-radius: 999px; flex-shrink: 0; box-shadow: 0 0 10px rgba(255, 255, 255, 0.16); }
        .accent-name { overflow: hidden; text-overflow: ellipsis; }
        .switch { width: 42px; height: 24px; flex-shrink: 0; display: flex; align-items: center; justify-content: flex-start; padding: 3px; border-radius: 999px; border: 1px solid var(--border-strong); background-color: var(--glass-2); cursor: pointer; }
        .switch.is-on { justify-content: flex-end; border-color: var(--accent-border); background-color: var(--accent); }
        .switch-knob { width: 16px; height: 16px; border-radius: 999px; flex-shrink: 0; background-color: var(--text-2); box-shadow: 0 2px 5px rgba(0, 0, 0, 0.3); }
        .switch.is-on .switch-knob { background-color: var(--accent-ink); }
        .settings-about { flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 12px 14px; border-radius: 16px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .settings-about-logo { border-radius: 14px; flex-shrink: 0; }
        .settings-about-text { min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .settings-about-title { font-size: 12.5px; font-weight: 800; color: var(--text); }
        .settings-about-sub { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .settings-foot { min-height: 40px; flex-shrink: 0; display: flex; align-items: center; gap: 7px; padding: 0 20px; border-top: 1px solid var(--border-soft); color: var(--muted); }
        .settings-foot-text { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }

        /* ---------- Software update center ---------- */
        .title-icon.has-update { color: var(--accent); background-color: var(--accent-soft); border: 1px solid var(--accent-border); }
        .modal.modal-update { width: 660px; }
        .update-head-line { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
        .update-ver-pill { padding: 2px 8px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 10px; font-weight: 700; white-space: nowrap; }
        .update-sub { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .update-status-box { flex-shrink: 0; display: flex; align-items: flex-start; gap: 10px; padding: 11px 12px; border-radius: 13px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .update-status-box.is-ok { border-color: var(--accent-border); background-image: linear-gradient(90deg, var(--accent-soft), transparent); }
        .update-status-box.is-error { border-color: rgba(255, 117, 117, 0.34); background-image: linear-gradient(90deg, rgba(255, 117, 117, 0.10), transparent); }
        .update-status-icon { width: 34px; height: 34px; border-radius: 11px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--accent); border: 1px solid var(--border-soft); }
        .update-status-icon.is-loading .aw-icon { animation: awaf-spin 1.5s linear infinite; }
        .update-status-icon.is-ok { background-color: var(--accent-soft); border-color: var(--accent-border); }
        .update-status-icon.is-error { color: var(--danger); border-color: rgba(255, 117, 117, 0.3); }
        .update-status-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .update-status-title { font-size: 12.5px; line-height: 18px; font-weight: 700; color: var(--text); }
        .update-status-sub { font-size: 11px; line-height: 17px; color: var(--text-2); white-space: normal; word-break: break-word; }
        .update-percent { flex-shrink: 0; font-size: 13px; font-weight: 800; color: var(--accent); }
        .update-release-card { flex-shrink: 0; display: flex; flex-direction: column; gap: 8px; padding: 12px; border-radius: 14px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .update-release-top { display: flex; align-items: center; gap: 9px; min-width: 0; }
        .update-release-icon { width: 32px; height: 32px; border-radius: 10px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .update-release-info { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .update-release-title { font-size: 12.5px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .update-release-sub { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .update-release-date { flex-shrink: 0; font-size: 10px; color: var(--faint); white-space: nowrap; }
        .update-release-chips { display: flex; align-items: center; gap: 5px; flex-wrap: wrap; }
        .update-chip { padding: 2px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 9.5px; font-weight: 600; white-space: nowrap; }
        .update-notes { max-height: 210px; overflow-y: auto; padding: 10px 12px; border-radius: 10px; border: 1px solid var(--border-soft); background-color: var(--code-bg); }
        .update-notes-text { font-size: 11px; line-height: 18px; color: var(--text-2); white-space: pre-wrap; word-break: break-word; }
        .update-progress-track { height: 8px; flex-shrink: 0; border-radius: 999px; background-color: var(--glass-2); border: 1px solid var(--border-soft); overflow: hidden; }
        .update-progress-fill { height: 100%; border-radius: 999px; background-image: linear-gradient(90deg, var(--accent), var(--accent-2)); }
        .update-hint { font-size: 10.5px; line-height: 16px; color: var(--muted); white-space: normal; }
        .update-foot { flex-shrink: 0; display: flex; align-items: flex-start; gap: 7px; padding: 9px 11px; border-radius: 11px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); }
        .update-foot-icon { color: var(--accent); flex-shrink: 0; margin-top: 1px; }
        .update-foot-text { flex: 1; min-width: 0; font-size: 10px; line-height: 16px; color: var(--muted); white-space: normal; word-break: break-word; }
        .update-path-box { flex-shrink: 0; display: flex; flex-direction: column; gap: 4px; padding: 9px 11px; border-radius: 11px; border: 1px solid var(--border-soft); background-color: var(--code-bg); }
        .update-path-label { font-size: 9px; font-weight: 700; letter-spacing: 0.5px; color: var(--faint); }
        .update-path-value { font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; line-height: 16px; color: var(--text-2); white-space: normal; word-break: break-all; }
        .update-path-hash { font-family: "Cascadia Mono", Consolas, monospace; font-size: 9.5px; line-height: 15px; color: var(--faint); white-space: normal; word-break: break-all; }
        .update-warn { font-size: 10.5px; line-height: 16px; color: var(--warning); white-space: normal; }
        .update-actions { flex-wrap: wrap; }
        .settings-update-actions { display: flex; flex-wrap: wrap; gap: 6px; }

        /* ---------- Task Center ---------- */
        .tc-backdrop { display: flex; align-items: center; justify-content: center; padding: 24px; background-color: rgba(2, 8, 12, 0.58); backdrop-filter: blur(12px); }
        .tc-panel { width: 780px; max-width: 92vw; max-height: 82vh; display: flex; flex-direction: column; overflow: hidden; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 30px 100px rgba(0, 0, 0, 0.58); }
        .tc-head { min-height: 62px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 10px 12px 10px 16px; border-bottom: 1px solid var(--border-soft); flex-wrap: wrap; }
        .tc-head-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .tc-head-text { min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .tc-title { font-size: 15px; line-height: 20px; font-weight: 800; color: var(--text); white-space: nowrap; }
        .tc-sub { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tc-head-btn { height: 28px; padding: 0 10px; font-size: 10.5px; }
        .tc-close { width: 30px; height: 30px; border-radius: 9px; }
        .tc-body { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: column; gap: 6px; padding: 10px 12px 12px 12px; }
        .tc-section { display: flex; align-items: center; gap: 7px; padding: 6px 4px 2px 4px; }
        .tc-section-title { font-size: 10px; font-weight: 800; letter-spacing: 0.7px; color: var(--faint); }
        .tc-section-count { padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 9.5px; font-weight: 700; }
        .tc-row { display: flex; align-items: flex-start; gap: 11px; padding: 11px 12px; border-radius: 15px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .tc-row:hover { border-color: var(--border); }
        .tc-history-row { background-color: transparent; }
        .tc-status-icon { width: 32px; height: 32px; border-radius: 10px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); border: 1px solid var(--border-soft); color: var(--text-2); }
        .tc-status-icon.status-running { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .tc-status-icon.status-running .aw-icon { animation: awaf-spin 1.4s linear infinite; }
        .tc-status-icon.status-paused { color: var(--warning); border-color: rgba(255, 196, 92, 0.32); background-color: rgba(255, 196, 92, 0.10); }
        .tc-status-icon.status-completed { color: var(--success); border-color: rgba(82, 224, 181, 0.32); background-color: rgba(82, 224, 181, 0.10); }
        .tc-status-icon.status-failed { color: var(--danger); border-color: rgba(255, 127, 127, 0.32); background-color: rgba(255, 127, 127, 0.10); }
        .tc-status-icon.status-cancelled { color: var(--muted); }
        .tc-row-main { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 5px; }
        .tc-row-top { display: flex; align-items: center; gap: 7px; min-width: 0; }
        .tc-row-title { font-size: 12px; line-height: 17px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tc-pill { flex-shrink: 0; padding: 2px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .status-paused .tc-pill { color: var(--warning); border-color: rgba(255, 196, 92, 0.32); }
        .status-running .tc-pill, .status-cancelling .tc-pill { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .status-completed .tc-pill { color: var(--success); border-color: rgba(82, 224, 181, 0.32); }
        .status-failed .tc-pill { color: var(--danger); border-color: rgba(255, 127, 127, 0.32); }
        .tc-percent { flex-shrink: 0; font-size: 10.5px; font-weight: 800; color: var(--accent); white-space: nowrap; }
        .tc-row-meta { font-size: 10px; line-height: 15px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tc-history-summary { font-size: 11px; line-height: 16px; color: var(--text-2); white-space: normal; word-break: break-word; }
        .tc-track { height: 5px; flex-shrink: 0; border-radius: 999px; background-color: var(--glass-2); overflow: hidden; }
        .tc-fill { height: 100%; border-radius: 999px; background-image: linear-gradient(90deg, var(--accent), var(--accent-2)); }
        .tc-row.status-paused .tc-fill { background-color: var(--warning); background-image: none; }
        .tc-track.is-indeterminate .tc-fill { background-color: var(--accent-border); background-image: none; animation: awaf-tc-slide 1.2s ease-in-out infinite; }
        .tc-row-actions { flex-shrink: 0; display: flex; align-items: center; gap: 4px; }
        .tc-action { width: 25px; height: 25px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .tc-action:hover { border-color: var(--accent-border); background-color: var(--accent-soft); color: var(--accent); }
        .tc-action-danger:hover { color: var(--danger); border-color: rgba(255, 127, 127, 0.34); background-color: rgba(255, 127, 127, 0.10); }
        .tc-action-resume { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .tc-action-retry { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .tc-empty { display: flex; flex-direction: column; align-items: center; gap: 6px; padding: 26px 18px 22px 18px; text-align: center; border-radius: 15px; border: 1px dashed var(--border-soft); background-color: var(--glass-1); }
        .tc-empty-icon { color: var(--success); }
        .tc-empty-title { font-size: 12.5px; font-weight: 700; color: var(--text); }
        .tc-empty-sub { max-width: 460px; font-size: 10.5px; line-height: 17px; color: var(--muted); white-space: normal; }
        .tc-foot { min-height: 38px; flex-shrink: 0; display: flex; align-items: center; gap: 12px; padding: 0 16px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .tc-foot-hint { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tc-foot-key { flex-shrink: 0; font-weight: 700; color: var(--text-2); }
        @keyframes awaf-tc-slide { 0% { transform: translateX(-120%); } 100% { transform: translateX(320%); } }

        /* ---------- Operation History ---------- */
        .hist-backdrop { display: flex; align-items: center; justify-content: center; padding: 24px; background-color: rgba(2, 8, 12, 0.58); backdrop-filter: blur(12px); }
        .hist-panel { width: 760px; max-width: 92vw; max-height: 82vh; display: flex; flex-direction: column; overflow: hidden; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 30px 100px rgba(0, 0, 0, 0.58); }
        .hist-head { min-height: 62px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 10px 12px 10px 16px; border-bottom: 1px solid var(--border-soft); flex-wrap: wrap; }
        .hist-head-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .hist-head-text { min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .hist-title { font-size: 15px; line-height: 20px; font-weight: 800; color: var(--text); white-space: nowrap; }
        .hist-sub { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .hist-head-actions { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
        .hist-head-btn { height: 28px; padding: 0 10px; font-size: 10.5px; gap: 5px; }
        .hist-close { width: 30px; height: 30px; border-radius: 9px; }
        .hist-body { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: column; gap: 12px; padding: 10px 12px 12px 12px; }
        .hist-section { display: flex; flex-direction: column; gap: 6px; }
        .hist-section-head { display: flex; align-items: center; gap: 7px; padding: 6px 4px 2px 4px; min-width: 0; }
        .hist-section-dot { width: 7px; height: 7px; border-radius: 999px; flex-shrink: 0; background-color: var(--accent); }
        .hist-section-redo .hist-section-dot { background-color: var(--faint); }
        .hist-section-title { font-size: 10.5px; font-weight: 800; letter-spacing: 0.6px; color: var(--text-2); white-space: nowrap; }
        .hist-section-count { padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 9.5px; font-weight: 700; flex-shrink: 0; }
        .hist-section-hint { font-size: 9.5px; color: var(--faint); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .hist-section-kbd { flex-shrink: 0; padding: 2px 7px; border-radius: 7px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); font-size: 9px; font-weight: 700; white-space: nowrap; }
        .hist-row { display: flex; align-items: flex-start; gap: 10px; padding: 10px 11px; border-radius: 13px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .hist-row:hover { border-color: var(--border); }
        .hist-row-icon { width: 31px; height: 31px; border-radius: 10px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); }
        .hist-row-undo .hist-row-icon { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .hist-row-main { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 4px; }
        .hist-row-top { display: flex; align-items: center; gap: 7px; min-width: 0; }
        .hist-row-title { font-size: 12px; line-height: 17px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .hist-pill { flex-shrink: 0; padding: 2px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .hist-pill-undoable { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .hist-pill-redoable { color: var(--warning); border-color: rgba(255, 196, 92, 0.34); background-color: rgba(255, 196, 92, 0.10); }
        .hist-row-kind { flex-shrink: 0; font-size: 9.5px; color: var(--muted); white-space: nowrap; }
        .hist-row-meta { display: flex; align-items: center; gap: 8px; min-width: 0; }
        .hist-row-detail { flex: 1; min-width: 0; font-size: 10.5px; line-height: 15px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .hist-row-time { flex-shrink: 0; font-size: 9.5px; color: var(--faint); white-space: nowrap; }
        .hist-empty { display: flex; flex-direction: column; align-items: center; gap: 5px; padding: 20px 16px 18px 16px; text-align: center; border-radius: 13px; border: 1px dashed var(--border-soft); background-color: var(--glass-1); }
        .hist-empty-icon { color: var(--muted); }
        .hist-section-undo .hist-empty-icon { color: var(--success); }
        .hist-empty-title { font-size: 12px; font-weight: 700; color: var(--text); }
        .hist-empty-sub { max-width: 460px; font-size: 10.5px; line-height: 17px; color: var(--muted); white-space: normal; }
        .hist-foot { min-height: 38px; flex-shrink: 0; display: flex; align-items: center; gap: 12px; padding: 0 16px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); overflow: hidden; }
        .hist-foot-hint { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .hist-foot-key { flex-shrink: 0; font-weight: 700; color: var(--text-2); }

        /* ---------- Focus treatment (override Fluent defaults on borderless fields) ---------- */
        .search-input:focus, .search-input:focus-visible,
        .cmdk-input:focus, .cmdk-input:focus-visible,
        .address-input:focus, .address-input:focus-visible {
            outline: none; border: none; border-radius: 0; box-shadow: none; background-color: transparent;
        }
        .modal-input:focus, .modal-input:focus-visible {
            outline: none; border: 1px solid var(--accent); box-shadow: 0 0 0 3px var(--accent-soft); background-color: var(--glass-2);
        }
        .btn:focus-visible, .icon-btn:focus-visible, .seg-btn:focus-visible, .seg-opt:focus-visible,
        .fav-tile:focus-visible, .tab-row:focus-visible, .crumb:focus-visible, .quick-card:focus-visible,
        .accent-swatch:focus-visible, .switch:focus-visible, .caption-btn:focus-visible, .ctx-quick-btn:focus-visible {
            outline: none; border-color: var(--accent-border); box-shadow: 0 0 0 2px var(--accent-soft);
        }

        /* ---------- Motion ---------- */
        @keyframes awaf-spin { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }
        .is-loading .aw-icon { animation: awaf-spin 1.7s linear infinite; }
        """;
}
