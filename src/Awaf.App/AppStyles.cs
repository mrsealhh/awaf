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
            --sel-bg: rgba(255, 255, 255, 0.09);
            --sel-border: rgba(255, 255, 255, 0.16);
            --sel-icon-bg: rgba(255, 255, 255, 0.10);
            --sel-icon-border: rgba(255, 255, 255, 0.16);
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
            --sel-bg: rgba(0, 0, 0, 0.07);
            --sel-border: rgba(0, 0, 0, 0.14);
            --sel-icon-bg: rgba(0, 0, 0, 0.08);
            --sel-icon-border: rgba(0, 0, 0, 0.14);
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

        /* ---------- Theme Studio presets ---------- */
        .app.preset-midnight, .app-scope.preset-midnight {
            --bg: #04070f;
            --glass-1: rgba(190, 210, 255, 0.035);
            --glass-2: rgba(190, 210, 255, 0.065);
            --glass-highlight: rgba(220, 232, 255, 0.075);
            --panel: rgba(7, 12, 26, 0.86);
            --panel-solid: #090f20;
            --sidebar-bg: rgba(3, 7, 18, 0.50);
            --hover: rgba(170, 195, 255, 0.05);
            --row-hover: rgba(170, 195, 255, 0.042);
            --table-head: rgba(170, 195, 255, 0.025);
            --border-soft: rgba(126, 156, 230, 0.09);
            --border: rgba(126, 156, 230, 0.16);
            --border-strong: rgba(126, 156, 230, 0.30);
            --code-bg: rgba(2, 5, 13, 0.80);
            --ql-bg: rgba(3, 7, 16, 0.80);
            --toast-bg: #0a1020;
            --hero-a: rgba(12, 20, 44, 0.95);
            --hero-b: rgba(8, 14, 32, 0.92);
            --hero-c: rgba(11, 10, 26, 0.94);
            --grid-line: rgba(120, 160, 255, 0.045);
            --scrollbar-thumb: rgba(150, 175, 240, 0.20);
            --shadow: 0 22px 64px rgba(0, 0, 0, 0.46);
            --glow-a: rgba(40, 84, 255, 0.30);
            --glow-b: rgba(110, 70, 255, 0.22);
            --glow-c: rgba(24, 180, 220, 0.14);
        }

        .app.theme-light.preset-midnight, .app-scope.theme-light.preset-midnight {
            --bg: #dfe6f5;
            --glass-1: rgba(255, 255, 255, 0.62);
            --glass-2: rgba(255, 255, 255, 0.91);
            --glass-highlight: rgba(255, 255, 255, 0.93);
            --panel: rgba(248, 250, 255, 0.85);
            --panel-solid: #f4f7ff;
            --sidebar-bg: rgba(232, 238, 252, 0.48);
            --hover: rgba(30, 55, 120, 0.055);
            --row-hover: rgba(30, 55, 120, 0.05);
            --table-head: rgba(30, 55, 120, 0.03);
            --border-soft: rgba(40, 62, 120, 0.10);
            --border: rgba(40, 62, 120, 0.17);
            --border-strong: rgba(40, 62, 120, 0.30);
            --code-bg: #eef2fb;
            --ql-bg: #eef2fb;
            --toast-bg: #ffffff;
            --hero-a: rgba(250, 252, 255, 0.96);
            --hero-b: rgba(235, 241, 255, 0.94);
            --hero-c: rgba(226, 234, 252, 0.95);
            --grid-line: rgba(50, 80, 160, 0.045);
            --scrollbar-thumb: rgba(40, 62, 120, 0.22);
            --shadow: 0 22px 60px rgba(30, 50, 110, 0.16);
            --glow-a: rgba(50, 110, 255, 0.20);
            --glow-b: rgba(110, 70, 255, 0.16);
            --glow-c: rgba(30, 170, 220, 0.12);
        }

        .app.preset-forest, .app-scope.preset-forest {
            --bg: #04100c;
            --glass-1: rgba(190, 255, 220, 0.035);
            --glass-2: rgba(190, 255, 220, 0.068);
            --glass-highlight: rgba(220, 255, 235, 0.08);
            --panel: rgba(7, 24, 18, 0.85);
            --panel-solid: #091e16;
            --sidebar-bg: rgba(3, 15, 11, 0.48);
            --hover: rgba(170, 255, 210, 0.05);
            --row-hover: rgba(170, 255, 210, 0.04);
            --table-head: rgba(170, 255, 210, 0.025);
            --border-soft: rgba(130, 225, 175, 0.09);
            --border: rgba(130, 225, 175, 0.16);
            --border-strong: rgba(130, 225, 175, 0.30);
            --code-bg: rgba(2, 12, 8, 0.78);
            --ql-bg: rgba(3, 14, 10, 0.78);
            --toast-bg: #0b2018;
            --hero-a: rgba(12, 46, 31, 0.95);
            --hero-b: rgba(8, 32, 23, 0.92);
            --hero-c: rgba(7, 24, 21, 0.94);
            --grid-line: rgba(130, 235, 180, 0.038);
            --scrollbar-thumb: rgba(160, 235, 195, 0.20);
            --shadow: 0 22px 64px rgba(0, 0, 0, 0.42);
            --glow-a: rgba(40, 210, 130, 0.26);
            --glow-b: rgba(70, 190, 200, 0.18);
            --glow-c: rgba(160, 220, 90, 0.12);
        }

        .app.theme-light.preset-forest, .app-scope.theme-light.preset-forest {
            --bg: #dcece2;
            --glass-1: rgba(255, 255, 255, 0.60);
            --glass-2: rgba(255, 255, 255, 0.90);
            --glass-highlight: rgba(255, 255, 255, 0.92);
            --panel: rgba(255, 255, 255, 0.85);
            --panel-solid: #f4faf6;
            --sidebar-bg: rgba(236, 249, 240, 0.48);
            --hover: rgba(16, 84, 48, 0.055);
            --row-hover: rgba(16, 84, 48, 0.05);
            --table-head: rgba(16, 84, 48, 0.03);
            --border-soft: rgba(18, 88, 52, 0.10);
            --border: rgba(18, 88, 52, 0.17);
            --border-strong: rgba(18, 88, 52, 0.30);
            --code-bg: #eef7f1;
            --ql-bg: #eef7f1;
            --toast-bg: #ffffff;
            --hero-a: rgba(252, 255, 253, 0.96);
            --hero-b: rgba(239, 250, 243, 0.94);
            --hero-c: rgba(228, 245, 235, 0.95);
            --grid-line: rgba(20, 110, 65, 0.04);
            --scrollbar-thumb: rgba(18, 88, 52, 0.22);
            --shadow: 0 22px 60px rgba(20, 70, 45, 0.15);
            --glow-a: rgba(40, 190, 120, 0.20);
            --glow-b: rgba(40, 160, 190, 0.15);
            --glow-c: rgba(190, 210, 80, 0.12);
        }

        .app.preset-sunset, .app-scope.preset-sunset {
            --bg: #150a12;
            --glass-1: rgba(255, 214, 228, 0.035);
            --glass-2: rgba(255, 214, 228, 0.068);
            --glass-highlight: rgba(255, 235, 220, 0.08);
            --panel: rgba(27, 14, 22, 0.85);
            --panel-solid: #20111a;
            --sidebar-bg: rgba(17, 8, 14, 0.48);
            --hover: rgba(255, 205, 190, 0.05);
            --row-hover: rgba(255, 205, 190, 0.04);
            --table-head: rgba(255, 205, 190, 0.025);
            --border-soft: rgba(255, 160, 150, 0.09);
            --border: rgba(255, 160, 150, 0.16);
            --border-strong: rgba(255, 160, 150, 0.30);
            --code-bg: rgba(15, 6, 12, 0.78);
            --ql-bg: rgba(17, 8, 13, 0.78);
            --toast-bg: #24131c;
            --hero-a: rgba(50, 22, 34, 0.95);
            --hero-b: rgba(36, 16, 28, 0.92);
            --hero-c: rgba(28, 13, 24, 0.94);
            --grid-line: rgba(255, 170, 160, 0.038);
            --scrollbar-thumb: rgba(255, 190, 180, 0.20);
            --shadow: 0 22px 64px rgba(0, 0, 0, 0.40);
            --glow-a: rgba(255, 110, 130, 0.28);
            --glow-b: rgba(255, 150, 70, 0.22);
            --glow-c: rgba(170, 80, 255, 0.14);
        }

        .app.theme-light.preset-sunset, .app-scope.theme-light.preset-sunset {
            --bg: #f4e6e4;
            --glass-1: rgba(255, 255, 255, 0.60);
            --glass-2: rgba(255, 255, 255, 0.90);
            --glass-highlight: rgba(255, 255, 255, 0.92);
            --panel: rgba(255, 248, 244, 0.85);
            --panel-solid: #fdf7f4;
            --sidebar-bg: rgba(255, 242, 236, 0.48);
            --hover: rgba(120, 50, 30, 0.055);
            --row-hover: rgba(120, 50, 30, 0.05);
            --table-head: rgba(120, 50, 30, 0.03);
            --border-soft: rgba(130, 55, 35, 0.10);
            --border: rgba(130, 55, 35, 0.17);
            --border-strong: rgba(130, 55, 35, 0.30);
            --code-bg: #f9efea;
            --ql-bg: #faf0eb;
            --toast-bg: #ffffff;
            --hero-a: rgba(255, 252, 249, 0.96);
            --hero-b: rgba(253, 243, 236, 0.94);
            --hero-c: rgba(250, 233, 228, 0.95);
            --grid-line: rgba(160, 70, 50, 0.04);
            --scrollbar-thumb: rgba(130, 55, 35, 0.22);
            --shadow: 0 22px 60px rgba(100, 40, 30, 0.15);
            --glow-a: rgba(255, 120, 110, 0.20);
            --glow-b: rgba(255, 160, 70, 0.18);
            --glow-c: rgba(190, 110, 220, 0.13);
        }

        .app.preset-mono, .app-scope.preset-mono {
            --bg: #0b0c0e;
            --glass-1: rgba(255, 255, 255, 0.035);
            --glass-2: rgba(255, 255, 255, 0.065);
            --glass-highlight: rgba(255, 255, 255, 0.075);
            --panel: rgba(18, 19, 21, 0.86);
            --panel-solid: #161719;
            --sidebar-bg: rgba(13, 14, 15, 0.50);
            --hover: rgba(255, 255, 255, 0.05);
            --row-hover: rgba(255, 255, 255, 0.042);
            --table-head: rgba(255, 255, 255, 0.024);
            --border-soft: rgba(220, 225, 235, 0.08);
            --border: rgba(220, 225, 235, 0.14);
            --border-strong: rgba(220, 225, 235, 0.26);
            --code-bg: rgba(9, 10, 12, 0.82);
            --ql-bg: rgba(12, 13, 14, 0.82);
            --toast-bg: #191a1c;
            --hero-a: rgba(28, 29, 32, 0.95);
            --hero-b: rgba(20, 21, 24, 0.92);
            --hero-c: rgba(17, 18, 20, 0.94);
            --grid-line: rgba(220, 225, 235, 0.03);
            --scrollbar-thumb: rgba(220, 225, 235, 0.20);
            --shadow: 0 22px 64px rgba(0, 0, 0, 0.45);
            --glow-a: rgba(200, 205, 215, 0.12);
            --glow-b: rgba(160, 170, 185, 0.10);
            --glow-c: rgba(120, 130, 145, 0.08);
        }

        .app.theme-light.preset-mono, .app-scope.theme-light.preset-mono {
            --bg: #eceef0;
            --glass-1: rgba(255, 255, 255, 0.64);
            --glass-2: rgba(255, 255, 255, 0.92);
            --glass-highlight: rgba(255, 255, 255, 0.95);
            --panel: rgba(252, 252, 253, 0.85);
            --panel-solid: #f8f8f9;
            --sidebar-bg: rgba(240, 241, 243, 0.50);
            --hover: rgba(30, 35, 45, 0.05);
            --row-hover: rgba(30, 35, 45, 0.045);
            --table-head: rgba(30, 35, 45, 0.028);
            --border-soft: rgba(40, 45, 55, 0.09);
            --border: rgba(40, 45, 55, 0.15);
            --border-strong: rgba(40, 45, 55, 0.27);
            --code-bg: #f1f2f4;
            --ql-bg: #f6f6f8;
            --toast-bg: #ffffff;
            --hero-a: rgba(255, 255, 255, 0.96);
            --hero-b: rgba(246, 247, 248, 0.94);
            --hero-c: rgba(240, 241, 243, 0.95);
            --grid-line: rgba(50, 55, 65, 0.04);
            --scrollbar-thumb: rgba(40, 45, 55, 0.20);
            --shadow: 0 22px 60px rgba(20, 25, 35, 0.14);
            --glow-a: rgba(150, 160, 175, 0.14);
            --glow-b: rgba(130, 140, 155, 0.12);
            --glow-c: rgba(110, 120, 135, 0.10);
        }

        /* Minimal preset: quiet charcoal/ink dark and warm paper light, no saturated surface tint. */
        .app.preset-minimal, .app-scope.preset-minimal {
            --bg: #121315;
            --glass-1: rgba(255, 255, 255, 0.028);
            --glass-2: rgba(255, 255, 255, 0.050);
            --glass-highlight: rgba(255, 255, 255, 0.050);
            --panel: rgba(24, 25, 28, 0.93);
            --panel-solid: #1c1d20;
            --sidebar-bg: rgba(18, 19, 22, 0.56);
            --hover: rgba(255, 255, 255, 0.040);
            --row-hover: rgba(255, 255, 255, 0.032);
            --table-head: rgba(255, 255, 255, 0.018);
            --border-soft: rgba(255, 255, 255, 0.065);
            --border: rgba(255, 255, 255, 0.10);
            --border-strong: rgba(255, 255, 255, 0.18);
            --text: #e8e8ea;
            --text-2: #b4b5b9;
            --muted: #85878c;
            --faint: #616369;
            --danger: #e07a7a;
            --success: #7cc4a4;
            --warning: #d6b074;
            --code-bg: #17181a;
            --code-text: #c9cacd;
            --tok-keyword: #d4a5b8;
            --tok-type: #9ab8cf;
            --tok-string: #9fc4ae;
            --tok-comment: #6e7076;
            --tok-number: #cfb48c;
            --tok-property: #a9c3c2;
            --tok-function: #a6b6d4;
            --tok-operator: #aeb0b4;
            --ql-bg: #17181b;
            --toast-bg: #1f2023;
            --hero-a: rgba(31, 32, 35, 0.96);
            --hero-b: rgba(25, 26, 29, 0.96);
            --hero-c: rgba(22, 23, 26, 0.97);
            --grid-line: rgba(255, 255, 255, 0);
            --scrollbar-thumb: rgba(255, 255, 255, 0.16);
            --scrollbar-track: rgba(255, 255, 255, 0.010);
            --shadow: 0 20px 56px rgba(0, 0, 0, 0.34);
            --glow-a: rgba(255, 255, 255, 0.030);
            --glow-b: rgba(255, 255, 255, 0.024);
            --glow-c: rgba(255, 255, 255, 0.016);
        }

        .app.theme-light.preset-minimal, .app-scope.theme-light.preset-minimal {
            --bg: #f4f2ee;
            --glass-1: rgba(255, 255, 255, 0.66);
            --glass-2: rgba(255, 255, 255, 0.92);
            --glass-highlight: rgba(255, 255, 255, 0.95);
            --panel: rgba(252, 251, 248, 0.93);
            --panel-solid: #faf9f6;
            --sidebar-bg: rgba(243, 241, 236, 0.58);
            --hover: rgba(30, 28, 24, 0.045);
            --row-hover: rgba(30, 28, 24, 0.038);
            --table-head: rgba(30, 28, 24, 0.022);
            --border-soft: rgba(40, 36, 30, 0.075);
            --border: rgba(40, 36, 30, 0.12);
            --border-strong: rgba(40, 36, 30, 0.20);
            --text: #22211f;
            --text-2: #4e4c48;
            --muted: #77746e;
            --faint: #9c9992;
            --danger: #c04a4a;
            --success: #3f8a6b;
            --warning: #a17424;
            --code-bg: #f0ede8;
            --code-text: #38352f;
            --tok-keyword: #96516c;
            --tok-type: #3f6f8f;
            --tok-string: #3c7a60;
            --tok-comment: #8b8880;
            --tok-number: #946a2e;
            --tok-property: #3a7779;
            --tok-function: #48628f;
            --tok-operator: #5d5a54;
            --ql-bg: #f2f0eb;
            --toast-bg: #ffffff;
            --hero-a: rgba(255, 255, 255, 0.97);
            --hero-b: rgba(249, 248, 244, 0.97);
            --hero-c: rgba(246, 244, 239, 0.98);
            --grid-line: rgba(40, 36, 30, 0);
            --scrollbar-thumb: rgba(40, 36, 30, 0.18);
            --scrollbar-track: rgba(40, 36, 30, 0.025);
            --shadow: 0 20px 54px rgba(40, 36, 30, 0.10);
            --glow-a: rgba(60, 58, 54, 0.030);
            --glow-b: rgba(60, 58, 54, 0.024);
            --glow-c: rgba(60, 58, 54, 0.016);
        }

        /* Minimal neutral accent beats .accent-* classes unless the user explicitly sets a custom accent.
           With .accent-custom the dynamic sheet passes the user color through flat, restrained controls. */
        .app.preset-minimal:not(.accent-custom), .app-scope.preset-minimal:not(.accent-custom) {
            --accent: #c7c8cc;
            --accent-2: #b0b2b8;
            --accent-hover: #d9dade;
            --accent-ink: #141518;
            --accent-soft: rgba(200, 202, 207, 0.10);
            --accent-border: rgba(200, 202, 207, 0.24);
            --accent-faint: rgba(200, 202, 207, 0.025);
            --accent-shadow: rgba(0, 0, 0, 0.24);
            --row-selected: rgba(200, 202, 207, 0.10);
        }

        .app.theme-light.preset-minimal:not(.accent-custom), .app-scope.theme-light.preset-minimal:not(.accent-custom) {
            --accent: #4c4b48;
            --accent-2: #5e5d59;
            --accent-hover: #3a3937;
            --accent-ink: #ffffff;
            --accent-soft: rgba(60, 58, 54, 0.08);
            --accent-border: rgba(60, 58, 54, 0.20);
            --accent-faint: rgba(60, 58, 54, 0.02);
            --accent-shadow: rgba(40, 36, 30, 0.12);
            --row-selected: rgba(60, 58, 54, 0.085);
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
        .bg-layer.has-backdrop .bg-glow { opacity: 0.16; }
        .bg-layer.has-backdrop .bg-grid { opacity: 0.18; }
        .bg-backdrop { position: absolute; left: 0; top: 0; right: 0; bottom: 0; overflow: hidden; pointer-events: none; }
        .bg-backdrop-image {
            position: absolute; left: 0; top: 0; width: 100%; height: 100%;
            object-fit: cover; opacity: var(--backdrop-opacity); pointer-events: none;
        }
        .bg-backdrop-dim {
            position: absolute; left: 0; top: 0; right: 0; bottom: 0; pointer-events: none;
            background-image: linear-gradient(180deg, rgba(4, 10, 14, 0.30), rgba(4, 10, 14, 0.48));
        }
        .theme-light .bg-backdrop-dim {
            background-image: linear-gradient(180deg, rgba(250, 250, 248, 0.30), rgba(250, 250, 248, 0.46));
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
        .btn.danger-solid { background-color: #c53030; border-color: #c53030; color: #ffffff; font-weight: 700; }
        .btn.danger-solid:hover { background-color: #cf3c3c; border-color: #cf3c3c; color: #ffffff; }
        .btn.danger-solid.disabled:hover { background-color: #c53030; border-color: #c53030; color: #ffffff; }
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
        .sidebar { width: 276px; flex-shrink: 0; min-height: 0; display: flex; flex-direction: column; border-right: 1px solid var(--border-soft); background-color: var(--sidebar-bg); }
        .sidebar-scroll { flex: 1; min-height: 0; overflow-y: auto; overflow-x: hidden; display: flex; flex-direction: column; gap: 9px; padding: 10px 10px 8px 10px; }
        .sidebar-foot { height: 46px; flex-shrink: 0; display: flex; align-items: center; gap: 6px; padding: 0 12px; border-top: 1px solid var(--border-soft); }
        .side-home {
            width: 100%; flex-shrink: 0; display: flex; align-items: center; gap: 10px;
            padding: 9px 10px; border-radius: 14px; border: 1px solid var(--border-soft);
            background-color: var(--glass-1); color: var(--text); cursor: pointer; text-align: left;
        }
        .side-home:hover { border-color: var(--border-strong); background-color: var(--glass-2); }
        .side-home.is-active { border-color: var(--sel-border); background-color: var(--sel-bg); box-shadow: inset 2px 0 0 var(--accent); }
        .home-orb { width: 34px; height: 34px; flex-shrink: 0; border-radius: 11px; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); color: var(--accent); border: 1px solid var(--accent-border); }
        .side-home-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .side-home-title { font-size: 13px; font-weight: 700; color: var(--text); white-space: nowrap; }
        .side-home-sub { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .side-home-arrow { color: var(--faint); flex-shrink: 0; }
        .side-section { flex-shrink: 0; display: flex; flex-direction: column; gap: 7px; }
        .side-section.is-collapsed { gap: 0; }
        .side-heading { min-height: 22px; display: flex; align-items: center; gap: 6px; padding: 0 4px; }
        .side-heading-row { min-height: 24px; display: flex; align-items: center; gap: 4px; }
        .side-heading-toggle {
            flex: 1; min-width: 0; height: 24px; padding: 0 6px;
            display: flex; align-items: center; gap: 6px;
            border: 1px solid transparent; border-radius: 7px;
            background-color: transparent; color: var(--text-2);
            font-family: inherit; cursor: pointer; text-align: left; box-sizing: border-box;
        }
        .side-heading-toggle:hover { background-color: var(--hover); border-color: var(--border-soft); color: var(--text); }
        .side-heading-chevron { flex-shrink: 0; color: var(--faint); }
        .side-heading-toggle:hover .side-heading-chevron { color: var(--text-2); }
        .side-heading-title { font-size: 11px; font-weight: 700; color: var(--text-2); letter-spacing: 0.3px; white-space: nowrap; }
        .side-heading-toggle:hover .side-heading-title { color: var(--text); }
        .side-heading-tag { margin-left: auto; font-size: 8px; font-weight: 800; color: var(--faint); letter-spacing: 1px; }
        .side-heading-count { margin-left: auto; padding: 1px 6px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); font-size: 9.5px; font-weight: 700; }
        .side-add { width: 24px; height: 24px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-shrink: 0; }
        .fav-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 6px; }
        .fav-tile {
            display: flex; flex-direction: row; align-items: center; justify-content: flex-start; gap: 7px;
            min-height: 38px; padding: 5px 7px; border-radius: 10px; border: 1px solid var(--border-soft);
            background-color: var(--glass-1); color: var(--text-2); cursor: pointer; text-align: left; min-width: 0;
        }
        .fav-tile:hover { background-color: var(--glass-2); border-color: var(--accent-border); color: var(--text); }
        .fav-tile.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); color: var(--text); }
        .fav-icon { width: 26px; height: 26px; border-radius: 8px; display: flex; align-items: center; justify-content: center; flex-shrink: 0; }
        .fav-label { flex: 1; min-width: 0; font-size: 11px; font-weight: 600; white-space: nowrap; max-width: 100%; overflow: hidden; text-overflow: ellipsis; }
        .side-show-more { width: 100%; min-height: 26px; display: flex; align-items: center; justify-content: center; padding: 3px 6px; border-radius: 8px; border: 1px dashed var(--border-soft); background-color: transparent; color: var(--muted); font-size: 9.5px; cursor: pointer; text-align: center; }
        .side-show-more:hover { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .side-pinned { gap: 2px; }
        .pinned-row { height: 32px; display: flex; align-items: center; gap: 8px; padding: 0 5px 0 9px; border-radius: 10px; border: 1px solid transparent; cursor: pointer; }
        .pinned-row:hover { background-color: var(--hover); }
        .pinned-row.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent); }
        .pinned-icon { color: var(--accent); flex-shrink: 0; }
        .pinned-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .unpin-btn { width: 24px; height: 24px; border-radius: 7px; opacity: 0.55; flex-shrink: 0; }
        .pinned-row:hover .unpin-btn { opacity: 1; }
        .side-drives { gap: 2px; }
        .drive-row { display: flex; align-items: flex-start; gap: 9px; padding: 7px 8px; border-radius: 12px; border: 1px solid transparent; cursor: pointer; }
        .drive-row:hover { background-color: var(--hover); border-color: var(--border-soft); }
        .drive-row.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent); }
        .drive-icon { width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--text-2); border: 1px solid var(--border-soft); }
        .drive-row.is-active .drive-icon { color: var(--accent); background-color: var(--sel-icon-bg); border-color: var(--sel-icon-border); }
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
        .tab-row.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent); }
        .tab-icon { width: 24px; height: 24px; border-radius: 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--text-2); }
        .tab-row.is-active .tab-icon { background-color: var(--sel-icon-bg); color: var(--accent); }
        .tab-text { flex: 1; min-width: 0; }
        .tab-title { font-size: 12px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tab-row.is-active .tab-title { color: var(--text); font-weight: 700; }
        .tab-pin { color: var(--accent); flex-shrink: 0; margin-right: 5px; }
        .tab-close { width: 24px; height: 24px; border-radius: 7px; opacity: 0; flex-shrink: 0; }
        .tab-row:hover .tab-close, .tab-row.is-active .tab-close { opacity: 0.8; }
        .tab-close:hover { opacity: 1; background-color: var(--glass-2); }
        .side-recent { gap: 3px; }
        .side-heading-action { width: 24px; height: 24px; border-radius: 7px; flex-shrink: 0; color: var(--muted); }
        .side-heading-action:hover { color: var(--danger); background-color: var(--hover); }
        .side-recent-list { display: flex; flex-direction: column; gap: 2px; }
        .side-recent-row { min-height: 40px; display: flex; align-items: center; gap: 8px; padding: 4px 6px 4px 7px; border-radius: 10px; border: 1px solid transparent; cursor: pointer; min-width: 0; }
        .side-recent-row:hover { background-color: var(--hover); border-color: var(--border-soft); }
        .side-recent-row.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent); }
        .side-recent-icon { width: 26px; height: 26px; border-radius: 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); border: 1px solid var(--border-soft); }
        .side-recent-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .side-recent-name { font-size: 11px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .side-recent-row.is-active .side-recent-name { color: var(--text); }
        .side-recent-path { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .side-recent-arrow { flex-shrink: 0; color: var(--faint); }
        .side-recent-empty { display: flex; align-items: center; gap: 7px; padding: 7px 8px; border-radius: 9px; border: 1px dashed var(--border-soft); color: var(--muted); font-size: 10px; line-height: 15px; }
        .side-settings { height: 32px; padding: 0 9px; gap: 7px; font-size: 11.5px; color: var(--text-2); border-radius: 9px; }
        .side-version { font-size: 10px; color: var(--faint); padding-right: 2px; }

        /* ---------- Main area & toolbar ---------- */
        .main-area { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 10px; padding: 10px 12px 0 12px; overflow: hidden; }
        .content-split { flex: 1; min-height: 0; display: flex; gap: 10px; overflow: hidden; }
        .dual-pane { flex: 1; min-height: 0; min-width: 0; display: flex; gap: 10px; overflow: hidden; }
        .split-pane {
            flex: 1 1 0; min-width: 0; min-height: 0; display: flex; flex-direction: column; gap: 8px;
            padding: 8px; border: 1px solid var(--border-soft); border-radius: 14px; background-color: var(--glass-1);
            transition: border-color 120ms ease, background-color 120ms ease;
        }
        .split-pane.is-active { border-color: var(--accent-border); background-color: var(--glass-2); box-shadow: inset 0 0 0 1px var(--accent-border); }
        .split-pane-header { height: 38px; flex-shrink: 0; gap: 6px; min-width: 0; }
        .split-pane-heading { display: flex; align-items: center; gap: 6px; min-width: 0; max-width: 190px; flex-shrink: 1; }
        .split-pane-badge {
            width: 22px; height: 22px; border-radius: 7px; flex-shrink: 0; display: flex; align-items: center; justify-content: center;
            font-size: 11px; font-weight: 700; color: var(--accent); background-color: var(--glass-2); border: 1px solid var(--border);
        }
        .split-pane.is-active .split-pane-badge { background-color: var(--accent-soft); border-color: var(--accent-border); }
        .split-pane-title { font-size: 12px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .split-pane-nav { display: flex; align-items: center; gap: 2px; flex-shrink: 0; }
        .split-nav-btn { width: 28px; height: 28px; border-radius: 8px; }
        .split-breadcrumbs { height: 32px; border-radius: 10px; font-size: 11.5px; }
        .split-pane-content { gap: 8px; }
        .split-file-card { min-width: 0; }
        .split-preview-pane { min-width: 0; max-width: none; }
        .split-preview-tag { font-size: 9px; letter-spacing: 0.08em; color: var(--faint); text-transform: uppercase; }
        .split-close-btn:hover { color: var(--danger); }
        .density-compact .dual-pane { gap: 7px; }
        .density-compact .split-pane { padding: 5px; gap: 5px; }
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
            background-color: var(--glass-2); box-shadow: none;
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
        .file-window-spacer { flex-shrink: 0; width: 100%; pointer-events: none; }
        .list-window-spacer { flex: 0 0 100%; width: 100%; pointer-events: none; }
        .file-row {
            height: 38px; flex-shrink: 0; display: grid; grid-template-columns: minmax(0, 1fr) 144px 120px 82px;
            align-items: center; column-gap: 8px; margin: 0 6px 2px 6px; padding: 0 12px;
            border-radius: 10px; border: 1px solid transparent; cursor: default;
        }
        .file-row.is-search { grid-template-columns: minmax(0, 1fr) 160px 136px 78px; }
        .file-row:hover { background-color: var(--row-hover); }
        .file-row.is-selected { background-color: var(--sel-bg); border-color: var(--sel-border); }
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
        .icon-card.is-selected { background-color: var(--sel-bg); border-color: var(--sel-border); }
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
        .list-item.is-selected { background-color: var(--sel-bg); border-color: var(--sel-border); }
        .list-item.is-cut { opacity: 0.55; }
        .list-icon { width: 24px; height: 24px; border-radius: 7px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .list-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 600; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .list-meta { flex-shrink: 0; max-width: 76px; font-size: 9px; color: var(--faint); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .list-link { color: var(--faint); flex-shrink: 0; }
        /* Photos gallery view */
        .photo-grid { display: flex; flex-wrap: wrap; align-content: flex-start; gap: 10px; padding: 14px 14px 18px 14px; }
        .photo-card { width: 212px; height: 212px; flex-shrink: 0; position: relative; display: flex; flex-direction: column; gap: 5px; padding: 8px 8px 9px 8px; border-radius: 18px; border: 1px solid var(--border-soft); background-color: var(--glass-1); cursor: default; }
        .photo-card:hover { background-color: var(--glass-2); border-color: var(--border-strong); }
        .photo-card.is-selected { background-color: var(--sel-bg); border-color: var(--sel-border); }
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
        .column-row.is-selected { background-color: var(--sel-bg); border-color: var(--sel-border); }
        .column-row.is-cut { opacity: 0.55; }
        .column-row-icon { width: 22px; height: 22px; border-radius: 6px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .column-row-name { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 500; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .column-row.is-selected .column-row-name { font-weight: 700; }
        .column-row.is-trail .column-row-name { color: var(--text-2); }
        .column-row-link { color: var(--faint); flex-shrink: 0; }
        .column-row-chevron { color: var(--faint); flex-shrink: 0; }
        .column-row.is-selected .column-row-chevron { color: var(--text-2); }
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
        .preview-shell { flex-shrink: 0; min-width: 0; display: flex; align-items: stretch; }
        .preview-resize-handle { width: 10px; flex-shrink: 0; cursor: col-resize; display: flex; align-items: center; justify-content: center; touch-action: none; }
        .preview-resize-handle::after { content: ""; width: 2px; height: 44px; border-radius: 999px; background-color: var(--border-soft); }
        .preview-resize-handle:hover::after, .preview-resize-handle.is-resizing::after { background-color: var(--accent); }
        .preview-pane {
            width: 100%; flex: 1; min-width: 0; flex-shrink: 1; min-height: 0; display: flex; flex-direction: column; overflow: hidden;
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
        .home-stats { flex-shrink: 0; display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; }
        .stat { min-width: 0; display: flex; align-items: center; gap: 11px; padding: 12px 13px; border-radius: 16px; border: 1px solid var(--border); background-color: var(--panel); box-shadow: 0 8px 28px rgba(0, 0, 0, 0.12); }
        .stat-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .stat-body { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .stat-line { display: flex; align-items: baseline; gap: 6px; min-width: 0; }
        .stat-value { font-size: 20px; line-height: 24px; font-weight: 800; color: var(--text); flex-shrink: 0; }
        .stat-label { font-size: 11px; font-weight: 600; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .stat-hint { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .home-columns { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; align-items: stretch; }
        .home-columns > .home-card { min-width: 0; height: 100%; }
        .home-col { min-width: 0; display: flex; flex-direction: column; gap: 12px; }
        .home-card { display: flex; flex-direction: column; min-width: 0; padding: 14px 16px 15px 16px; border-radius: 18px; border: 1px solid var(--border); background-color: var(--panel); box-shadow: 0 10px 34px rgba(0, 0, 0, 0.12); }
        .home-card-head { display: flex; align-items: center; gap: 8px; margin-bottom: 11px; }
        .home-card-title-wrap { min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .home-card-title { font-size: 13.5px; font-weight: 700; color: var(--text); }
        .home-card-sub { font-size: 8.5px; font-weight: 800; letter-spacing: 0.9px; color: var(--faint); }
        .card-action { width: 28px; height: 28px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .home-quick-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 7px; }
        .home-quick-wrap { display: flex; flex-direction: column; flex: 1; }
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
        .home-tips { display: flex; flex-direction: column; justify-content: center; gap: 10px; flex: 1; }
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
        .cmdk-backdrop, .ql-backdrop, .ctx-backdrop, .modal-backdrop, .settings-backdrop, .tc-backdrop, .hist-backdrop { position: fixed; left: 0; top: 0; right: 0; bottom: 0; }
        .ctx-backdrop { z-index: 10; }
        .settings-backdrop { z-index: 20; }
        .ql-backdrop { z-index: 40; }
        .tc-backdrop { z-index: 45; }
        .hist-backdrop { z-index: 46; }
        .cmdk-backdrop { z-index: 50; }
        .cmdk-backdrop.quick-search-backdrop { z-index: 48; }
        .modal-backdrop { z-index: 65; }
        .toast-layer { z-index: 1000; position: fixed; left: 0; right: 0; bottom: 46px; padding: 0 16px; display: flex; justify-content: center; pointer-events: none; }
        .toast { pointer-events: auto; max-width: calc(100vw - 32px); min-height: 44px; display: flex; align-items: flex-start; gap: 10px; padding: 10px 10px 10px 14px; border-radius: 14px; border: 1px solid var(--border-strong); background-color: var(--toast-bg); opacity: 1; background-image: none; backdrop-filter: none; box-shadow: 0 18px 50px rgba(0, 0, 0, 0.42); color: var(--text); }
        .toast-icon { flex-shrink: 0; margin-top: 2px; }
        .toast.tone-success .toast-icon { color: var(--success); }
        .toast.tone-warning .toast-icon { color: var(--warning); }
        .toast.tone-error .toast-icon { color: var(--danger); }
        .toast.tone-info .toast-icon { color: var(--accent); }
        .toast-text { flex: 1 1 auto; min-width: 0; max-width: 640px; padding: 0 2px; font-size: 12.5px; font-weight: 500; line-height: 19px; color: var(--text); white-space: normal; overflow-wrap: anywhere; word-break: break-word; }
        .toast-action-btn { align-self: center; color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .toast-close { width: 26px; height: 26px; border-radius: 8px; flex-shrink: 0; align-self: flex-start; margin-top: 1px; }

        /* ---------- Command palette ---------- */
        .cmdk-backdrop { display: flex; align-items: flex-start; justify-content: center; padding-top: 9vh; background-color: rgba(2, 8, 12, 0.58); backdrop-filter: blur(12px); }
        .cmdk-panel { width: 680px; max-width: 90vw; max-height: 620px; display: flex; flex-direction: column; overflow: hidden; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 28px 90px rgba(0, 0, 0, 0.55); }
        .cmdk-head { height: 58px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 0 14px 0 18px; border-bottom: 1px solid var(--border-soft); }
        .cmdk-search-icon { color: var(--accent); flex-shrink: 0; }
        .cmdk-input { flex: 1; min-width: 0; height: 46px; padding: 0; border: none; border-radius: 0; background-color: transparent; color: var(--text); font-size: 15px; box-shadow: none; }
        .cmdk-list { flex: 1; min-height: 0; max-height: 416px; overflow-y: auto; display: flex; flex-direction: column; gap: 2px; padding: 8px; }
        .cmdk-item { min-height: 48px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 6px 10px; border-radius: 12px; border: 1px solid transparent; cursor: pointer; }
        .cmdk-item.is-active, .quick-search-row.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); }
        .cmdk-icon { width: 30px; height: 30px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--text-2); }
        .cmdk-item.is-active .cmdk-icon { background-color: var(--sel-icon-bg); color: var(--accent); }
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

        /* ---------- Quick Search content options ---------- */
        .quick-search-content-options { flex-shrink: 0; display: flex; flex-direction: row; flex-wrap: wrap; align-items: center; gap: 6px; padding: 7px 16px; border-bottom: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .quick-search-opt-label { font-size: 10px; font-weight: 700; color: var(--muted); white-space: nowrap; }
        .quick-search-opt-btn { height: 26px; padding: 0 9px; border-radius: 999px; font-size: 10.5px; white-space: nowrap; }
        .quick-search-opt-btn.is-active { border-color: var(--accent-border); color: var(--accent); background-color: var(--accent-soft); font-weight: 700; }
        .quick-search-opt-globs { flex: 1 1 200px; min-width: 160px; height: 26px; padding: 0 9px; border: 1px solid var(--border); border-radius: 8px; background-color: var(--glass-1); color: var(--text); font-size: 11px; }
        .quick-search-opt-globs:focus-visible { border-color: var(--accent); }
        .quick-search-context { font-family: Consolas, ui-monospace, monospace; color: var(--faint); }
        .quick-search-opt-multihit { font-variant-numeric: tabular-nums; }
        .quick-search-content-group { flex-shrink: 0; display: flex; flex-direction: column; gap: 2px; margin: 2px 0 6px 0; padding: 4px; border: 1px solid var(--border-soft); border-radius: 12px; background-color: var(--glass-1); }
        .quick-search-content-group-head { min-height: 40px; display: flex; align-items: center; gap: 10px; padding: 4px 8px; border-radius: 8px; background-color: var(--glass-2); }
        .quick-search-content-hitcount { flex-shrink: 0; padding: 2px 6px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .quick-search-content-hit { min-height: 34px; margin-left: 26px; padding: 5px 10px; gap: 8px; align-items: flex-start; border-radius: 10px; }
        .quick-search-hit-text { gap: 1px; }
        .quick-search-hit-location { color: var(--accent); font-weight: 700; font-size: 10px; }
        .quick-search-content-group .quick-search-snippet { display: block; }
        .app.solid-mode .quick-search-content-options, .app-scope.solid-mode .quick-search-content-options { background-color: var(--solid-header); border-bottom-color: var(--solid-border-soft); }
        .app.solid-mode .quick-search-opt-btn, .app-scope.solid-mode .quick-search-opt-btn { border-radius: 4px; }
        .app.solid-mode .quick-search-opt-globs, .app-scope.solid-mode .quick-search-opt-globs { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .quick-search-content-group, .app-scope.solid-mode .quick-search-content-group { border-radius: 4px; background-color: var(--solid-control); border-color: var(--solid-border-soft); }
        .app.solid-mode .quick-search-content-group-head, .app-scope.solid-mode .quick-search-content-group-head { border-radius: 4px; background-color: var(--solid-header); }
        .app.solid-mode .quick-search-content-hitcount, .app-scope.solid-mode .quick-search-content-hitcount { border-radius: 4px; background-color: var(--solid-control); border-color: var(--solid-border); }
        .app.solid-mode .quick-search-content-hit, .app-scope.solid-mode .quick-search-content-hit { border-radius: 4px; }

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
        .ctx-popup-root {
            width: 100%; height: 100%; box-sizing: border-box; overflow: hidden;
            border-radius: 8px; border: 1px solid var(--border-strong); background-color: var(--panel-solid);
        }
        .ctx-popup-root .ctx-menu-popup {
            position: static; width: 100%; height: 100%; max-width: 100%; max-height: 100%;
            border-radius: 0; border: none; background-color: transparent; box-shadow: none;
        }
        .ctx-menu {
            position: fixed; width: 336px; max-width: calc(100vw - 16px); max-height: calc(100vh - 16px); overflow-y: auto; overflow-x: hidden;
            display: flex; flex-direction: column; gap: 2px; padding: 8px;
            border-radius: 18px; border: 1px solid var(--border-strong); background-color: var(--panel-solid);
            box-shadow: 0 24px 70px rgba(0, 0, 0, 0.55);
            scrollbar-width: thin; scrollbar-color: var(--scrollbar-thumb) transparent; scrollbar-gutter: stable; overscroll-behavior: contain;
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
        .ctx-item { min-height: 34px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 0 10px; border-radius: 10px; border: 1px solid transparent; cursor: pointer; }
        .ctx-item:hover { background-color: var(--accent-soft); border-color: var(--accent-border); }
        .ctx-item.danger { color: var(--danger); }
        .ctx-item.danger .ctx-icon { color: var(--danger); }
        .ctx-item.danger:hover { background-color: var(--glass-2); border-color: var(--border-strong); }
        .ctx-item.disabled { opacity: 0.36; cursor: default; }
        .ctx-item.disabled:hover { background-color: transparent; border-color: transparent; }
        .ctx-icon { width: 16px; height: 16px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; color: var(--text-2); }
        .ctx-item:hover .ctx-icon { color: var(--accent); }
        .ctx-item.danger:hover .ctx-icon { color: var(--danger); }
        .ctx-label { flex: 1; min-width: 0; font-size: 12px; font-weight: 500; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ctx-hint { flex-shrink: 0; font-size: 10px; color: var(--faint); white-space: nowrap; }
        .ctx-sep { height: 1px; flex-shrink: 0; margin: 4px 6px; background-color: var(--border-soft); }
        .ctx-section { padding: 6px 10px 3px 10px; font-size: 10px; font-weight: 700; color: var(--faint); letter-spacing: 0.6px; }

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
        .modal-actions-three { justify-content: space-between; }
        .modal-check-row { display: flex; align-items: center; gap: 10px; padding: 8px 10px; border-radius: 11px; border: 1px solid var(--border-soft); background-color: var(--glass-1); cursor: pointer; }
        .modal-check-label { flex: 1; min-width: 0; font-size: 12px; color: var(--text-2); }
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
        /* The sheet floats 10px inside the window edges so its border and scrollbar stay outside the
           native resize-border hit zone (Windows reports HTLEFT/HTRIGHT etc. for the outer ~8px before
           the app hit-test callback runs). Without this inset the settings scrollbar cannot be grabbed. */
        .settings-drawer { position: absolute; right: 10px; top: 10px; bottom: 10px; width: 940px; max-width: calc(100vw - 20px); display: flex; flex-direction: column; overflow: hidden; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: -18px 12px 80px rgba(0, 0, 0, 0.48); }
        .settings-head { height: 66px; flex-shrink: 0; display: flex; align-items: center; gap: 11px; padding: 0 14px 0 20px; border-bottom: 1px solid var(--border-soft); }
        .settings-head-icon { width: 36px; height: 36px; border-radius: 11px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .settings-head-text { display: flex; flex-direction: column; gap: 2px; }
        .settings-title { font-size: 16px; line-height: 20px; font-weight: 800; color: var(--text); }
        .settings-tag { font-size: 8.5px; font-weight: 800; letter-spacing: 1.2px; color: var(--faint); }
        .settings-close { width: 30px; height: 30px; border-radius: 9px; }
        .settings-search { width: 236px; height: 32px; flex-shrink: 0; display: flex; align-items: center; gap: 6px; padding: 0 9px; border-radius: 10px; border: 1px solid var(--border); background-color: var(--glass-1); }
        .settings-search:focus-within { border-color: var(--accent-border); }
        .settings-search-input { flex: 1; min-width: 0; height: 28px; padding: 0; border: none; border-radius: 0; background-color: transparent; color: var(--text); font-size: 11.5px; box-shadow: none; }
        .settings-search-clear { width: 22px; height: 22px; }
        .settings-search-empty { flex-shrink: 0; padding: 18px 16px; border-radius: 14px; border: 1px dashed var(--border); color: var(--muted); font-size: 11.5px; text-align: center; }
        .settings-scroll { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: column; gap: 12px; padding: 16px 18px 96px 18px; }
        .settings-main { flex: 1; min-height: 0; display: flex; overflow: hidden; }
        .settings-nav { width: 208px; flex-shrink: 0; display: flex; flex-direction: column; gap: 4px; padding: 14px 10px 12px 12px; border-right: 1px solid var(--border-soft); overflow-y: auto; }
        .settings-nav-head { display: flex; flex-direction: column; gap: 2px; padding: 2px 8px 8px 8px; }
        .settings-nav-head-title { font-size: 11px; font-weight: 800; color: var(--text-2); }
        .settings-nav-head-sub { font-size: 8.5px; font-weight: 800; letter-spacing: 1px; color: var(--faint); }
        .settings-nav-item { width: 100%; min-height: 54px; display: flex; align-items: center; gap: 9px; padding: 7px 8px; border-radius: 11px; border: 1px solid transparent; background-color: transparent; color: var(--text-2); cursor: pointer; text-align: left; box-sizing: border-box; }
        .settings-nav-item:hover { background-color: var(--hover); border-color: var(--border-soft); color: var(--text); }
        .settings-nav-item.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--text); box-shadow: inset 2px 0 0 var(--accent); }
        .settings-nav-icon { width: 30px; height: 30px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); border: 1px solid var(--border-soft); color: var(--muted); }
        .settings-nav-item:hover .settings-nav-icon { color: var(--text-2); }
        .settings-nav-item.is-active .settings-nav-icon { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--accent); }
        .settings-nav-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .settings-nav-label { font-size: 11.5px; font-weight: 700; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .settings-nav-item:hover .settings-nav-label, .settings-nav-item.is-active .settings-nav-label { color: var(--text); }
        .settings-nav-desc { font-size: 9px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .settings-nav-chevron { flex-shrink: 0; color: var(--faint); }
        .settings-nav-item.is-active .settings-nav-chevron { color: var(--accent); }
        .settings-nav-hint { margin-top: auto; display: flex; align-items: flex-start; gap: 6px; padding: 8px; border-radius: 10px; border: 1px dashed var(--border-soft); color: var(--muted); font-size: 9.5px; line-height: 15px; }
        .settings-nav-hint .icon, .settings-nav-hint svg { flex-shrink: 0; margin-top: 1px; color: var(--faint); }
        .settings-category-panel { display: flex; flex-direction: column; gap: 12px; }
        .settings-category-panel.is-active { display: flex; }
        .settings-category-intro { display: flex; align-items: center; gap: 11px; padding: 12px 14px; border-radius: 16px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .settings-category-orb { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .settings-category-copy { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .settings-category-title { font-size: 14px; font-weight: 800; color: var(--text); }
        .settings-category-desc { font-size: 10.5px; line-height: 16px; color: var(--muted); white-space: normal; }
        .settings-category-tag { flex-shrink: 0; padding: 4px 8px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--faint); font-size: 8.5px; font-weight: 800; letter-spacing: 0.8px; }
        .settings-nav-item:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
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
        .accent-swatch.is-active { border-color: var(--sel-border); background-color: var(--sel-bg); color: var(--text); }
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
        /* ---------- Theme Studio ---------- */
        .settings-drawer, .modal, .cmdk-panel, .ql-window, .tc-panel { backdrop-filter: blur(24px) saturate(145%); }
        .theme-solid-row { display: flex; min-width: 0; padding: 0; }
        .solid-mode-card {
            width: 100%; min-height: 46px; height: 100%; padding: 5px 8px; display: flex; align-items: center; justify-content: space-between; gap: 7px;
            border-radius: 12px; border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text); cursor: pointer; text-align: left;
        }
        .solid-mode-card:hover { border-color: var(--border-strong); background-color: var(--glass-2); }
        .solid-mode-card.is-active { border-color: var(--accent-border); background-color: var(--accent-soft); }
        .solid-mode-main { flex: 1; min-width: 0; display: flex; align-items: center; gap: 9px; }
        .solid-mode-swatch { position: relative; width: 22px; height: 22px; border-radius: 6px; flex-shrink: 0; overflow: hidden; border: 1px solid var(--border-strong); background-color: var(--panel-solid); }
        .solid-mode-swatch::after { content: ""; position: absolute; left: 0; top: 0; bottom: 0; width: 4px; background-color: var(--accent); }
        .solid-mode-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .solid-mode-title { font-size: 11px; line-height: 14px; font-weight: 800; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .solid-mode-desc { font-size: 8.5px; line-height: 10px; color: var(--muted); white-space: normal; overflow: hidden; display: -webkit-box; -webkit-line-clamp: 3; -webkit-box-orient: vertical; }
        .solid-mode-card.is-active .solid-mode-desc { color: var(--text-2); }
        .solid-mode-switch { flex-shrink: 0; pointer-events: none; }
        .theme-preview {
            display: flex; flex-direction: column; gap: 5px; padding: 7px 9px 8px 9px;
            border-radius: 14px; border: 1px solid var(--border); background-color: var(--panel);
            box-shadow: 0 10px 28px var(--accent-shadow); overflow: hidden;
        }
        .theme-preview-top { display: flex; align-items: center; gap: 8px; min-width: 0; }
        .theme-preview-accent {
            width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0;
            background-image: linear-gradient(135deg, var(--accent), var(--accent-2));
            box-shadow: 0 5px 14px var(--accent-shadow); border: 1px solid var(--accent-border);
        }
        .theme-preview-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .theme-preview-title { font-size: 11px; line-height: 14px; font-weight: 800; color: var(--text); }
        .theme-preview-sub { font-size: 9px; line-height: 12px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .theme-preview-chip {
            flex-shrink: 0; padding: 2px 7px; border-radius: 999px; border: 1px solid var(--accent-border);
            background-color: var(--accent-soft); color: var(--accent); font-size: 8px; font-weight: 800; letter-spacing: 0.7px;
        }
        .theme-preview-panel {
            display: flex; flex-direction: column; gap: 1px; padding: 3px; border-radius: 8px;
            border: 1px solid var(--border-soft); background-color: var(--glass-1);
        }
        .theme-preview-row { height: 16px; display: flex; align-items: center; gap: 6px; padding: 0 5px; border-radius: 5px; border: 1px solid transparent; }
        .theme-preview-row.is-selected { background-color: var(--sel-bg); border-color: var(--sel-border); }
        .theme-preview-dot { width: 9px; height: 9px; border-radius: 3px; flex-shrink: 0; background-color: var(--accent-soft); border: 1px solid var(--accent-border); }
        .theme-preview-row.is-selected .theme-preview-dot { background-color: var(--accent); }
        .theme-preview-line { flex: 1; min-width: 0; height: 4px; border-radius: 999px; background-color: var(--border-strong); opacity: 0.55; }
        .theme-preview-row.is-selected .theme-preview-line { background-color: var(--text-2); opacity: 0.85; }
        .theme-preview-meta { width: 42px; height: 4px; border-radius: 999px; background-color: var(--border); opacity: 0.7; flex-shrink: 0; }
        .theme-preset-grid { display: grid; grid-template-columns: repeat(6, minmax(0, 1fr)); gap: 6px; }
        .theme-preset-card {
            min-width: 0; height: 56px; min-height: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 2px; padding: 4px 3px;
            border-radius: 10px; border: 1px solid var(--border-soft); background-color: var(--glass-1);
            color: var(--text-2); cursor: pointer; text-align: center;
        }
        .theme-preset-card:hover { border-color: var(--border-strong); background-color: var(--glass-2); color: var(--text); }
        .theme-preset-card.is-active { border-color: var(--sel-border); background-color: var(--sel-bg); color: var(--text); box-shadow: none; }
        .theme-preset-swatch { width: 100%; height: 14px; border-radius: 5px; border: 1px solid rgba(255, 255, 255, 0.14); flex-shrink: 0; }
        .theme-preset-swatch.preset-swatch-classic { background-image: linear-gradient(135deg, #0d3b45, #204c86 52%, #5a3bb0); }
        .theme-preset-swatch.preset-swatch-midnight { background-image: linear-gradient(135deg, #050a1c, #1c2f7a 58%, #4c2aa8); }
        .theme-preset-swatch.preset-swatch-forest { background-image: linear-gradient(135deg, #062018, #176a43 58%, #2f7f82); }
        .theme-preset-swatch.preset-swatch-sunset { background-image: linear-gradient(135deg, #2a0f1d, #a63f4f 55%, #d9853e); }
        .theme-preset-swatch.preset-swatch-mono { background-image: linear-gradient(135deg, #15171a, #5a5f68 58%, #9aa0aa); }
        .theme-preset-swatch.preset-swatch-minimal { background-image: linear-gradient(135deg, #17181b, #4a4b4f 58%, #e6e2da); }
        .theme-preset-name { font-size: 10px; font-weight: 700; color: var(--text); white-space: nowrap; }
        .theme-preset-sub { font-size: 7px; font-weight: 800; letter-spacing: 0.6px; color: var(--faint); white-space: nowrap; }
        .theme-custom-row { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
        .theme-hex-input {
            flex: 1; min-width: 104px; height: 32px; padding: 0 10px; border-radius: 9px;
            border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text);
            font-family: "Cascadia Mono", Consolas, monospace; font-size: 11.5px; letter-spacing: 0.3px;
        }
        .theme-hex-input:focus, .theme-hex-input:focus-visible { outline: none; border-color: var(--accent); box-shadow: none; }
        .theme-custom-actions { display: flex; align-items: center; gap: 5px; flex-shrink: 0; }
        .theme-custom-status { display: flex; align-items: center; gap: 6px; min-height: 14px; font-size: 10px; color: var(--muted); white-space: normal; }
        .theme-accent-chip { display: inline-flex; align-items: center; gap: 5px; padding: 2px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 9.5px; font-weight: 600; white-space: nowrap; }
        .theme-accent-dot { width: 10px; height: 10px; border-radius: 999px; flex-shrink: 0; border: 1px solid rgba(255, 255, 255, 0.22); }
        .theme-seg { display: flex; align-items: center; gap: 3px; padding: 3px; border: 1px solid var(--border); border-radius: 11px; background-color: var(--glass-2); flex-wrap: wrap; }
        .theme-seg .seg-opt { flex: 1 1 0; justify-content: center; min-width: 48px; padding: 0 6px; font-size: 10px; }
        .theme-seg .seg-opt.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--accent); font-weight: 700; }
        .theme-row { gap: 7px; padding: 7px 2px; }
        .theme-row .set-desc, .theme-dual-cell .set-desc { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .theme-dual-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; padding: 8px 2px 6px 2px; border-top: 1px solid var(--border-soft); }
        .theme-dual-cell { min-width: 0; display: flex; flex-direction: column; gap: 5px; padding: 6px 8px 7px 8px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .theme-dual-cell .theme-seg { width: 100%; }
        .theme-dual-cell .seg-opt { min-width: 0; padding: 0 3px; }
        .theme-reset-row { display: flex; align-items: center; gap: 10px; }
        .theme-accent-swatch-custom { border-style: dashed; }
        .theme-accent-swatch-custom.is-active { border-style: solid; }
        .theme-accent-swatch-custom .accent-dot { background-image: linear-gradient(135deg, var(--accent), var(--accent-2)); }

        /* ---------- Theme Studio compact studio layout ---------- */
        .settings-scroll > .set-section:first-child { padding: 8px 11px 5px 11px; gap: 0; }
        .theme-top-grid { display: grid; grid-template-columns: minmax(0, 0.95fr) minmax(0, 0.95fr) minmax(0, 1.1fr); gap: 7px; align-items: stretch; padding-bottom: 4px; }
        .theme-preview {
            flex-direction: row; align-items: center; gap: 6px; padding: 4px 7px; min-height: 38px;
            border-radius: 12px; border: 1px solid var(--border); background-color: var(--panel);
            box-shadow: 0 8px 22px var(--accent-shadow); overflow: hidden;
        }
        .theme-preview-accent { width: 24px; height: 24px; border-radius: 8px; flex-shrink: 0; background-image: linear-gradient(135deg, var(--accent), var(--accent-2)); box-shadow: 0 4px 12px var(--accent-shadow); border: 1px solid var(--accent-border); }
        .theme-preview-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .theme-preview-title { font-size: 10.5px; line-height: 13px; font-weight: 800; color: var(--text); }
        .theme-preview-sub { font-size: 8.5px; line-height: 11px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .theme-preview-chip { flex-shrink: 0; padding: 2px 6px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 7.5px; font-weight: 800; letter-spacing: 0.6px; }
        .theme-reset-btn { height: 24px; padding: 0 7px; font-size: 9.5px; border-radius: 8px; flex-shrink: 0; }
        .theme-mode-cell { min-width: 0; display: flex; flex-direction: column; justify-content: center; gap: 2px; padding: 3px 7px 4px 7px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .theme-mode-controls { display: flex; align-items: center; justify-content: space-between; gap: 5px; min-width: 0; }
        .theme-mode-controls .settings-seg { padding: 1px; border-radius: 8px; }
        .theme-mode-controls .seg-opt { height: 20px; padding: 0 6px; font-size: 9.5px; }
        .theme-motion { display: flex; align-items: center; gap: 4px; flex-shrink: 0; }
        .theme-mini-label { font-size: 9px; color: var(--muted); white-space: nowrap; }
        .theme-motion .switch { width: 30px; height: 18px; padding: 2px; }
        .theme-motion .switch-knob { width: 12px; height: 12px; }
        .theme-block { display: flex; flex-direction: column; gap: 2px; padding: 2px 2px; border-top: 1px solid var(--border-soft); }
        .theme-block-head { display: flex; align-items: baseline; gap: 6px; min-width: 0; }
        .theme-block-head .set-title { font-size: 11.5px; flex-shrink: 0; }
        .theme-block-head .set-desc { flex: 1; min-width: 0; font-size: 9.5px; line-height: 12px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .theme-preset-card { height: 36px; padding: 2px 3px; gap: 1px; border-radius: 9px; }
        .theme-preset-swatch { height: 10px; border-radius: 4px; }
        .theme-preset-name { font-size: 9.5px; line-height: 10px; }
        .theme-preset-sub { font-size: 6.5px; line-height: 7px; letter-spacing: 0.4px; }
        .theme-accent-grid { display: grid; grid-template-columns: minmax(0, 1.1fr) minmax(0, 0.9fr); gap: 7px; padding: 4px 2px; border-top: 1px solid var(--border-soft); }
        .theme-accent-cell { min-width: 0; display: flex; flex-direction: column; gap: 2px; padding: 3px 6px 4px 6px; border-radius: 11px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .theme-hex-input { height: 26px; min-width: 84px; padding: 0 8px; font-size: 10.5px; border-radius: 8px; }
        .theme-custom-actions .btn.sm, .theme-accent-cell .btn.sm { height: 24px; padding: 0 7px; font-size: 9.5px; border-radius: 8px; }
        .theme-accent-cell .accent-row { grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 4px; }
        .theme-accent-cell .accent-swatch { height: 26px; padding: 0 3px; gap: 4px; font-size: 9px; border-radius: 8px; }
        .theme-accent-cell .accent-dot { width: 9px; height: 9px; }
        .theme-custom-status { min-height: 13px; gap: 5px; overflow: hidden; }
        .theme-custom-status .set-desc { flex: 1; min-width: 0; font-size: 9px; line-height: 11px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .theme-accent-chip { padding: 1px 6px; font-size: 8.5px; }
        .theme-accent-dot { width: 8px; height: 8px; }
        .theme-dual-grid { padding: 4px 2px 0 2px; gap: 7px; border-top: 1px solid var(--border-soft); }
        .theme-dual-cell { padding: 3px 6px; gap: 3px; border-radius: 11px; }
        .theme-seg { padding: 2px; border-radius: 9px; }
        .theme-seg .seg-opt { height: 22px; padding: 0 4px; font-size: 9.5px; }
        .theme-backdrop-block { display: flex; flex-direction: column; padding: 4px 2px 2px 2px; border-top: 1px solid var(--border-soft); }
        .theme-backdrop-row { display: flex; align-items: center; gap: 5px; min-width: 0; }
        .theme-backdrop-label { flex-shrink: 0; font-size: 11.5px; font-weight: 700; color: var(--text); }
        .theme-backdrop-input {
            flex: 1; min-width: 100px; height: 24px; padding: 0 7px; border-radius: 8px;
            border: 1px solid var(--border); background-color: var(--glass-1); color: var(--text);
            font-size: 10px; box-sizing: border-box;
        }
        .theme-backdrop-input:focus, .theme-backdrop-input:focus-visible { outline: none; border-color: var(--accent); box-shadow: none; }
        .theme-backdrop-block .btn.sm { height: 24px; padding: 0 7px; font-size: 9.5px; border-radius: 8px; }

        /* ---------- Remappable shortcuts (Settings → 快捷键) ---------- */
        .keymap-section { gap: 8px; padding-bottom: 12px; }
        .keymap-head { align-items: center; padding-bottom: 0; flex-wrap: wrap; gap: 7px; }
        .keymap-desc { padding: 0 2px; }
        .keymap-status { padding: 4px 8px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); font-size: 10.5px; line-height: 16px; color: var(--text-2); white-space: normal; }
        .keymap-status.is-error { border-color: rgba(255, 117, 117, 0.42); background-color: rgba(255, 117, 117, 0.10); color: var(--danger); }
        .keymap-group { display: flex; flex-direction: column; gap: 4px; }
        .keymap-group-head { display: flex; align-items: baseline; gap: 6px; padding: 3px 2px 0 2px; }
        .keymap-group-title { font-size: 10.5px; font-weight: 800; color: var(--text-2); }
        .keymap-group-tag { font-size: 8px; font-weight: 800; letter-spacing: 0.8px; color: var(--faint); }
        .keymap-group-rows { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 4px 8px; }
        .keymap-row { min-height: 34px; display: flex; align-items: center; gap: 5px; padding: 3px 5px 3px 8px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .keymap-row.is-custom { border-color: var(--accent-border); background-color: var(--accent-soft); }
        .keymap-row.is-capturing { border-color: var(--accent); outline: 2px solid var(--accent); outline-offset: -2px; box-shadow: none; }
        .keymap-label-col { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .keymap-label { font-size: 10.5px; font-weight: 600; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .keymap-default-hint { font-size: 8.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .keymap-pill { flex-shrink: 0; height: 24px; min-width: 92px; padding: 0 8px; border-radius: 8px; font-family: "Cascadia Mono", Consolas, "Microsoft YaHei UI", monospace; font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .keymap-pill.is-capturing { color: var(--accent); border-color: var(--accent-border); }
        .keymap-reset { width: 22px; height: 22px; border-radius: 7px; flex-shrink: 0; color: var(--muted); }
        .keymap-reset:hover { color: var(--accent); background-color: var(--hover); }
        .density-compact .keymap-row { min-height: 30px; }
        .density-compact .keymap-pill { height: 22px; }
        .theme-backdrop-status { flex: 0 1 auto; min-width: 0; max-width: 130px; font-size: 9px; line-height: 12px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .theme-backdrop-status.is-error { color: var(--danger); }
        .theme-backdrop-opacity { flex-shrink: 0; }
        .theme-backdrop-opacity .seg-opt { min-width: 40px; padding: 0 5px; }
        .theme-preview-backdrop { width: 24px; height: 24px; border-radius: 8px; object-fit: cover; flex-shrink: 0; border: 1px solid var(--border-soft); }

        /* ---------- Compact density ---------- */
        .density-compact .titlebar { height: 46px; }
        .density-compact .title-brand { width: 232px; }
        .density-compact .sidebar { width: 252px; }
        .density-compact .sidebar-scroll { gap: 6px; padding: 7px 8px 6px 8px; }
        .density-compact .sidebar-foot { height: 38px; }
        .density-compact .side-home { padding: 7px 9px; border-radius: 12px; }
        .density-compact .fav-tile { min-height: 32px; padding: 3px 6px; gap: 5px; }
        .density-compact .fav-icon { width: 30px; height: 30px; border-radius: 9px; }
        .density-compact .pinned-row { height: 27px; }
        .density-compact .drive-row { padding: 5px 7px; gap: 7px; }
        .density-compact .drive-icon { width: 25px; height: 25px; }
        .density-compact .tab-row { height: 30px; }
        .density-compact .main-area { gap: 7px; padding: 7px 10px 0 10px; }
        .density-compact .content-split { gap: 7px; }
        .density-compact .toolbar { height: 38px; gap: 6px; }
        .density-compact .breadcrumbs, .density-compact .address-wrap { height: 34px; border-radius: 11px; }
        .density-compact .search-box { height: 32px; border-radius: 10px; }
        .density-compact .search-input { height: 30px; }
        .density-compact .cmdk-trigger { height: 32px; border-radius: 10px; }
        .density-compact .file-head { height: 30px; }
        .density-compact .file-scroll { padding: 2px 0 5px 0; }
        .density-compact .file-row { height: 30px; margin: 0 5px 1px 5px; padding: 0 10px; border-radius: 8px; column-gap: 6px; }
        .density-compact .file-icon { width: 22px; height: 22px; border-radius: 6px; }
        .density-compact .cell-name { gap: 7px; }
        .density-compact .file-name { font-size: 12px; }
        .density-compact .cell-muted { font-size: 11px; }
        .density-compact .list-grid { gap: 1px 5px; padding: 9px 10px 12px 10px; }
        .density-compact .list-item { width: 214px; height: 27px; padding: 0 7px 0 5px; gap: 6px; }
        .density-compact .list-icon { width: 21px; height: 21px; border-radius: 6px; }
        .density-compact .icon-grid { gap: 4px; padding: 9px 9px 12px 9px; }
        .density-compact .icon-card { width: 118px; height: 132px; padding: 9px 5px 6px 5px; gap: 4px; border-radius: 13px; }
        .density-compact .icon-thumb { width: 72px; height: 72px; border-radius: 18px; }
        .density-compact .icon-thumb.has-image { width: 68px; height: 68px; border-radius: 15px; }
        .density-compact .photo-grid { gap: 7px; padding: 10px 10px 12px 10px; }
        .density-compact .photo-card { width: 186px; height: 184px; padding: 6px 6px 7px 6px; gap: 4px; border-radius: 15px; }
        .density-compact .photo-thumb { height: 122px; }
        .density-compact .column-pane-head { height: 28px; }
        .density-compact .column-row { height: 28px; margin-bottom: 0; }
        .density-compact .column-row-icon { width: 20px; height: 20px; }
        .density-compact .preview-pane { border-radius: 16px; }
        .density-compact .preview-head { height: 38px; }
        .density-compact .preview-data { gap: 9px; padding: 11px; }
        .density-compact .preview-meta { gap: 5px; padding-top: 9px; }
        .density-compact .statusbar { height: 28px; gap: 7px; }
        .density-compact .status-text, .density-compact .status-hint, .density-compact .status-selected { font-size: 10px; }
        .density-compact .clip-chip, .density-compact .watch-chip, .density-compact .task-center-btn { height: 23px; }
        .density-compact .task-chip { height: 25px; }
        .density-compact .home { gap: 10px; }
        .density-compact .home-hero { min-height: 188px; padding: 20px 24px; }
        .density-compact .home-stats { gap: 9px; }
        .density-compact .stat { padding: 9px 11px; }
        .density-compact .home-columns { gap: 9px; }
        .density-compact .home-col { gap: 9px; }
        .density-compact .home-card { padding: 11px 13px 12px 13px; }
        .density-compact .recent-row { height: 36px; }
        .density-compact .quick-card { padding: 7px 9px; }
        .density-compact .settings-head { height: 56px; }
        .density-compact .settings-scroll { gap: 8px; padding: 12px 14px 84px 14px; }
        .density-compact .settings-nav { width: 196px; padding: 10px 8px; }
        .density-compact .settings-nav-item { min-height: 46px; padding: 5px 7px; }
        .density-compact .settings-category-intro { padding: 9px 11px; }
        .density-compact .settings-category-orb { width: 32px; height: 32px; }
        .density-compact .set-section { padding: 10px 12px 6px 12px; }
        .density-compact .set-row { min-height: 42px; padding: 6px 2px; }
        .density-compact .set-row.vertical { gap: 7px; }
        .density-compact .settings-foot { min-height: 34px; }
        .density-compact .theme-preview { padding: 5px 6px; gap: 5px; }
        .density-compact .theme-preset-card { padding: 2px 3px; gap: 1px; }
        .density-compact .solid-mode-card { min-height: 40px; padding: 3px 6px; }
        .density-compact .solid-mode-desc { font-size: 8px; line-height: 9px; -webkit-line-clamp: 2; }
        .density-compact .modal { gap: 10px; padding: 16px; }
        .density-compact .cmdk-item { min-height: 40px; padding: 4px 9px; }
        .density-compact .ctx-item { min-height: 28px; }
        .density-compact .ctx-quick-btn { padding: 5px 2px 4px 2px; }
        .density-compact .tc-row { padding: 8px 10px; gap: 8px; }

        /* ---------- Minimal preset: remove decorative noise, keep controls calm and readable ---------- */
        .app.preset-minimal .bg-glow, .app-scope.preset-minimal .bg-glow,
        .app.preset-minimal .bg-grid, .app-scope.preset-minimal .bg-grid,
        .app.preset-minimal .hero-glow, .app-scope.preset-minimal .hero-glow { opacity: 0; }
        .app.preset-minimal .bg-layer.has-backdrop .bg-glow, .app-scope.preset-minimal .bg-layer.has-backdrop .bg-glow,
        .app.preset-minimal .bg-layer.has-backdrop .bg-grid, .app-scope.preset-minimal .bg-layer.has-backdrop .bg-grid { opacity: 0; }
        .app.preset-minimal .home-hero, .app-scope.preset-minimal .home-hero {
            background-image: linear-gradient(180deg, var(--hero-a), var(--hero-c));
            box-shadow: none;
        }
        .app.preset-minimal .btn.primary, .app-scope.preset-minimal .btn.primary,
        .app.preset-minimal .btn.primary.disabled:hover, .app-scope.preset-minimal .btn.primary.disabled:hover {
            background-image: none; background-color: var(--accent); border-color: var(--border-strong);
            color: var(--accent-ink); box-shadow: none;
        }
        .app.preset-minimal .btn.primary:hover, .app-scope.preset-minimal .btn.primary:hover {
            background-image: none; background-color: var(--accent-hover); border-color: var(--border-strong);
            color: var(--accent-ink); box-shadow: none;
        }
        .app.preset-minimal .side-home.is-active, .app-scope.preset-minimal .side-home.is-active,
        .app.preset-minimal .cmdk-item.is-active, .app-scope.preset-minimal .cmdk-item.is-active {
            background-image: none; background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: none;
        }
        .app.preset-minimal .side-home.is-active, .app-scope.preset-minimal .side-home.is-active {
            box-shadow: inset 2px 0 0 var(--accent);
        }
        .app.preset-minimal .tab-row.is-active, .app-scope.preset-minimal .tab-row.is-active {
            background-image: none; background-color: var(--sel-bg); border-color: var(--sel-border);
            box-shadow: inset 2px 0 0 var(--accent);
        }
        .app.preset-minimal .file-row.is-selected, .app-scope.preset-minimal .file-row.is-selected,
        .app.preset-minimal .column-row.is-selected, .app-scope.preset-minimal .column-row.is-selected {
            background-image: none; background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: none;
        }
        .app.preset-minimal .icon-card.is-selected, .app-scope.preset-minimal .icon-card.is-selected,
        .app.preset-minimal .list-item.is-selected, .app-scope.preset-minimal .list-item.is-selected,
        .app.preset-minimal .photo-card.is-selected, .app-scope.preset-minimal .photo-card.is-selected {
            background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: none;
        }
        .app.preset-minimal .drive-fill, .app-scope.preset-minimal .drive-fill,
        .app.preset-minimal .update-progress-fill, .app-scope.preset-minimal .update-progress-fill,
        .app.preset-minimal .tc-fill, .app-scope.preset-minimal .tc-fill,
        .app.preset-minimal .theme-preview-accent, .app-scope.preset-minimal .theme-preview-accent {
            background-image: none; background-color: var(--accent); box-shadow: none;
        }
        .app.preset-minimal .search-banner, .app-scope.preset-minimal .search-banner,
        .app.preset-minimal .preview-media-hero, .app-scope.preset-minimal .preview-media-hero,
        .app.preset-minimal .preview-archive-head, .app-scope.preset-minimal .preview-archive-head,
        .app.preset-minimal .update-status-box.is-ok, .app-scope.preset-minimal .update-status-box.is-ok {
            background-image: none;
        }
        .app.preset-minimal .theme-preview, .app-scope.preset-minimal .theme-preview { box-shadow: none; }
        .app.preset-minimal .theme-preview-row.is-selected, .app-scope.preset-minimal .theme-preview-row.is-selected {
            background-image: none; background-color: var(--sel-bg); border-color: var(--sel-border);
        }
        .app.preset-minimal .theme-preview-row.is-selected .theme-preview-line, .app-scope.preset-minimal .theme-preview-row.is-selected .theme-preview-line {
            background-image: none; background-color: var(--text-2);
        }
        .app.preset-minimal .btn:focus-visible, .app-scope.preset-minimal .btn:focus-visible,
        .app.preset-minimal .icon-btn:focus-visible, .app-scope.preset-minimal .icon-btn:focus-visible,
        .app.preset-minimal .seg-btn:focus-visible, .app-scope.preset-minimal .seg-btn:focus-visible,
        .app.preset-minimal .seg-opt:focus-visible, .app-scope.preset-minimal .seg-opt:focus-visible,
        .app.preset-minimal .accent-swatch:focus-visible, .app-scope.preset-minimal .accent-swatch:focus-visible,
        .app.preset-minimal .theme-preset-card:focus-visible, .app-scope.preset-minimal .theme-preset-card:focus-visible {
            border-color: var(--accent); outline: 2px solid var(--accent); outline-offset: -2px; box-shadow: none;
        }

        /* ---------- Focus treatment (override Fluent defaults on borderless fields) ---------- */
        .search-input:focus, .search-input:focus-visible,
        .cmdk-input:focus, .cmdk-input:focus-visible,
        .address-input:focus, .address-input:focus-visible {
            outline: none; border: none; border-radius: 0; box-shadow: none; background-color: transparent;
        }
        .modal-input:focus, .modal-input:focus-visible {
            outline: none; border: 1px solid var(--accent); box-shadow: none; background-color: var(--glass-2);
        }
        .btn:focus-visible, .icon-btn:focus-visible, .seg-btn:focus-visible, .seg-opt:focus-visible,
        .fav-tile:focus-visible, .side-home:focus-visible, .tab-row:focus-visible, .crumb:focus-visible, .quick-card:focus-visible,
        .accent-swatch:focus-visible, .switch:focus-visible, .caption-btn:focus-visible, .ctx-quick-btn:focus-visible,
        .th:focus-visible, .cmdk-trigger:focus-visible, .cmdk-item:focus-visible, .ctx-item:focus-visible,
        .file-row:focus-visible, .icon-card:focus-visible, .list-item:focus-visible, .photo-card:focus-visible,
        .column-row:focus-visible, .drive-row:focus-visible, .pinned-row:focus-visible, .library-nav-row:focus-visible,
        .theme-preset-card:focus-visible, .keymap-pill:focus-visible, .keymap-reset:focus-visible,
        .home-pin-chip:focus-visible, .quick-search-row:focus-visible, .solid-mode-card:focus-visible {
            outline: 2px solid var(--accent); outline-offset: -2px; border-color: var(--accent); box-shadow: none;
        }
        .search-input:focus-visible, .cmdk-input:focus-visible, .address-input:focus-visible,
        .ql-find-input:focus-visible, .lib-input:focus-visible, .theme-backdrop-input:focus-visible,
        .theme-hex-input:focus-visible, .quick-search-input:focus-visible, .modal-input:focus-visible {
            outline: none; caret-color: var(--accent);
        }
        .search-box:focus-within, .quick-search-head:focus-within { border-color: var(--accent); box-shadow: none; }

        /* ---------- Quick Look content search ---------- */
        .ql-find-toggle.is-active { background-color: var(--accent-soft); border-color: var(--accent-border); color: var(--accent); }
        .ql-find-bar { flex-shrink: 0; display: flex; align-items: center; gap: 7px; padding: 6px 12px; border-bottom: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .ql-find-icon { color: var(--muted); flex-shrink: 0; }
        .ql-find-input { width: 190px; height: 28px; padding: 0 9px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text); font-size: 11.5px; }
        .ql-find-input:focus, .ql-find-input:focus-visible { outline: none; border-color: var(--accent); box-shadow: none; background-color: var(--glass-2); }
        .ql-find-count { min-width: 54px; font-size: 10.5px; font-weight: 700; color: var(--text-2); font-variant-numeric: tabular-nums; white-space: nowrap; }
        .ql-find-message { flex: 1; min-width: 0; font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .ql-find-btn { width: 26px; height: 26px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .preview-code.ql-text-lines { display: flex; flex-direction: column; white-space: normal; }
        .preview-text-line { min-height: 21px; padding: 0 3px; margin: 0 -3px; border-radius: 4px; font-family: inherit; font-size: inherit; line-height: inherit; white-space: pre-wrap; word-break: break-word; }
        .preview-md-block { border-radius: 6px; padding: 1px 4px; margin: -1px -4px; }
        .preview-text-line.has-find-match, .code-line.has-find-match, .preview-md-block.has-find-match { background-color: var(--accent-faint); }
        .preview-text-line.ql-find-current-line, .code-line.ql-find-current-line, .preview-md-block.ql-find-current-block { background-color: var(--accent-soft); box-shadow: inset 2px 0 0 var(--accent); }
        .code-line.ql-find-current-line .code-src { color: var(--text); }

        /* ---------- Motion ---------- */
        @keyframes awaf-spin { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }
        .is-loading .aw-icon { animation: awaf-spin 1.7s linear infinite; }

        /* ---------- Aggregated libraries (sidebar, banner, rows, settings) ---------- */
        .library-nav-list { display: flex; flex-direction: column; gap: 3px; }
        .library-nav-row { min-height: 38px; width: 100%; display: flex; align-items: center; gap: 9px; padding: 4px 8px 4px 7px; border-radius: 11px; border: 1px solid transparent; background-color: transparent; color: var(--text); cursor: pointer; text-align: left; }
        .library-nav-row:hover { background-color: var(--hover); border-color: var(--border-soft); }
        .library-nav-row.is-active { background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent); }
        .library-nav-icon { width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .library-nav-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .library-nav-name { font-size: 12px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .library-nav-meta { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .library-nav-arrow { color: var(--faint); flex-shrink: 0; }

        .library-banner { background-image: linear-gradient(90deg, var(--accent-soft), transparent); }
        .library-crumbs { cursor: default; }
        .crumb-static { display: inline-flex; align-items: center; height: 26px; padding: 0 5px; font-size: 11.5px; font-weight: 600; color: var(--text-2); white-space: nowrap; }
        .crumb-static.is-current { color: var(--text); font-weight: 700; }
        .library-readonly-tag { flex-shrink: 0; display: inline-flex; align-items: center; height: 21px; padding: 0 8px; margin-left: 5px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--muted); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .library-manage-top { flex-shrink: 0; height: 28px; margin-left: 4px; }

        .file-head.is-library { grid-template-columns: minmax(0, 1fr) 168px 118px 104px 76px; }
        .file-row.is-library { grid-template-columns: minmax(0, 1fr) 168px 118px 104px 76px; }
        .file-row.is-library .cell-location { font-size: 10.5px; }
        .file-row.is-library .cell-type { font-size: 10.5px; }

        .lib-section { gap: 9px; padding-bottom: 12px; }
        .lib-section-head { align-items: center; padding-bottom: 0; flex-wrap: wrap; gap: 7px; }
        .lib-section-desc { padding: 0 2px 2px 2px; }
        .lib-reset-all { margin-left: auto; }
        .lib-card { display: flex; flex-direction: column; gap: 7px; padding: 9px 10px 10px 10px; border-radius: 13px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .lib-card.is-disabled { opacity: 0.72; }
        .lib-card-head { display: flex; align-items: center; gap: 8px; min-width: 0; }
        .lib-card-icon { width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; }
        .lib-card-title-wrap { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .lib-card-title { font-size: 12px; font-weight: 800; color: var(--text); }
        .lib-card-sub { font-size: 10px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .lib-sources { display: flex; flex-direction: column; gap: 3px; }
        .lib-source-row { min-height: 28px; display: flex; align-items: center; gap: 7px; padding: 2px 4px 2px 7px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .lib-source-row.is-missing { border-color: rgba(255, 117, 117, 0.34); background-image: linear-gradient(90deg, rgba(255, 117, 117, 0.10), transparent); }
        .lib-source-icon { flex-shrink: 0; color: var(--muted); display: flex; align-items: center; }
        .lib-source-row.is-missing .lib-source-icon { color: var(--danger); }
        .lib-source-path { flex: 1; min-width: 0; font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; direction: ltr; }
        .lib-source-missing { flex-shrink: 0; padding: 1px 6px; border-radius: 999px; border: 1px solid rgba(255, 117, 117, 0.34); color: var(--danger); font-size: 9px; font-weight: 700; white-space: nowrap; }
        .lib-source-remove { width: 22px; height: 22px; border-radius: 7px; flex-shrink: 0; color: var(--muted); }
        .lib-source-remove:hover { color: var(--danger); background-color: var(--hover); }
        .lib-empty { padding: 5px 6px; border-radius: 8px; border: 1px dashed var(--border-soft); font-size: 10.5px; color: var(--muted); }
        .lib-add-row { display: flex; align-items: center; gap: 6px; flex-wrap: nowrap; }
        .lib-input { flex: 1; min-width: 0; height: 30px; padding: 0 9px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text); font-size: 11px; }
        .lib-input:focus, .lib-input:focus-visible { outline: none; border-color: var(--accent); box-shadow: none; }
        .lib-add-btn, .lib-reset-btn { flex-shrink: 0; height: 28px; white-space: nowrap; }
        .density-compact .library-nav-row { min-height: 32px; padding: 3px 7px; }
        .density-compact .library-nav-icon { width: 24px; height: 24px; border-radius: 8px; }
        .density-compact .lib-card { padding: 7px 8px 8px 8px; gap: 5px; }
        .density-compact .lib-source-row { min-height: 25px; }

        /* ---- v0.9 internal drag & drop + sidebar tab drag reorder ---- */
        .marquee-box { position: fixed; pointer-events: none; z-index: 55; border: 1px solid var(--accent); border-radius: 2px; background-color: var(--accent-soft); box-shadow: 0 0 0 1px rgba(255, 255, 255, 0.04) inset; }
        .drag-layer { position: fixed; inset: 0; pointer-events: none; z-index: 60; }
        .drag-ghost { position: fixed; display: flex; flex-direction: column; gap: 5px; min-width: 168px; max-width: 300px; padding: 8px 10px; border-radius: 12px; border: 1px solid var(--accent-border); background-color: var(--panel-solid); box-shadow: 0 14px 34px rgba(0, 0, 0, 0.32); pointer-events: none; }
        .drag-ghost.is-invalid { border-color: rgba(255, 117, 117, 0.55); }
        .drag-ghost-head { display: flex; align-items: center; gap: 7px; min-width: 0; }
        .drag-ghost-icon { width: 24px; height: 24px; border-radius: 7px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); }
        .drag-ghost-title { flex: 1; min-width: 0; font-size: 11.5px; font-weight: 800; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .drag-ghost-badge { flex-shrink: 0; padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); font-size: 9.5px; font-weight: 700; color: var(--text-2); }
        .drag-ghost-badge.is-copy { border-color: var(--accent-border); color: var(--accent); }
        .drop-indicator { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; pointer-events: none; }
        .drop-indicator.is-target { color: var(--accent); font-weight: 700; }
        .drop-indicator.is-invalid { color: var(--danger); font-weight: 700; }
        .file-row.is-drag-source, .list-item.is-drag-source, .icon-card.is-drag-source, .photo-card.is-drag-source { opacity: 0.55; }
        .file-row.is-drop-target, .list-item.is-drop-target, .icon-card.is-drop-target, .photo-card.is-drop-target { outline: 2px solid var(--accent); outline-offset: -2px; background-color: var(--accent-soft); }
        .file-row.is-drop-invalid, .list-item.is-drop-invalid, .icon-card.is-drop-invalid, .photo-card.is-drop-invalid { outline: 2px solid var(--danger); outline-offset: -2px; background-color: rgba(255, 117, 117, 0.10); }
        .tab-row.is-tab-dragging { outline: 2px solid var(--accent); outline-offset: -2px; background-color: var(--accent-soft); opacity: 0.92; }
        /* ---- v0.10 expanded drop targets: breadcrumb ancestors, sidebar tabs, blank file-area background ---- */
        .crumb.is-drop-target { outline: 2px solid var(--accent); outline-offset: -2px; background-color: var(--accent-soft); color: var(--text); }
        .crumb.is-drop-invalid { outline: 2px solid var(--danger); outline-offset: -2px; background-color: rgba(255, 117, 117, 0.10); }
        .tab-row.is-drop-target { outline: 2px solid var(--accent); outline-offset: -2px; background-color: var(--accent-soft); }
        .tab-row.is-drop-invalid { outline: 2px solid var(--danger); outline-offset: -2px; background-color: rgba(255, 117, 117, 0.10); }
        .file-card.is-drop-target { outline: 2px dashed var(--accent-border); outline-offset: -3px; }
        .file-card.is-drop-invalid { outline: 2px dashed rgba(255, 117, 117, 0.45); outline-offset: -3px; }
        /* v0.11 cross-partition drop zones: sidebar places/drives, home cards, Columns panes/rows */
        .drive-row.is-drop-target, .fav-tile.is-drop-target, .pinned-row.is-drop-target, .quick-card.is-drop-target,
        .home-drive.is-drop-target, .recent-row.is-drop-target, .home-pin-chip.is-drop-target,
        .column-pane.is-drop-target, .column-row.is-drop-target { outline: 2px solid var(--accent); outline-offset: -2px; background-color: var(--accent-soft); }
        .drive-row.is-drop-invalid, .fav-tile.is-drop-invalid, .pinned-row.is-drop-invalid, .quick-card.is-drop-invalid,
        .home-drive.is-drop-invalid, .recent-row.is-drop-invalid, .home-pin-chip.is-drop-invalid,
        .column-pane.is-drop-invalid, .column-row.is-drop-invalid { outline: 2px solid var(--danger); outline-offset: -2px; background-color: rgba(255, 117, 117, 0.10); }
        .column-row.is-drag-source { opacity: 0.55; }
        /* v0.9 Recycle Bin virtual view & Shell icons */
        .file-head.is-recycle, .file-row.is-recycle { grid-template-columns: minmax(0, 1fr) 190px 132px 82px; }
        .file-row.is-recycle .cell-location { font-size: 10.5px; }
        .recycle-banner .search-banner-icon { color: #f5b45a; }
        .side-recycle { margin-top: 4px; }
        .side-recycle .recycle-orb { background-color: rgba(245, 180, 90, 0.14); color: #f5b45a; }
        .recycle-quick-card .quick-card-icon { color: #f5b45a; }
        .shell-icon { flex-shrink: 0; object-fit: contain; }
        .recycle-restore-btn, .recycle-delete-btn, .recycle-empty-btn { white-space: nowrap; }

        /* ---------- Solid color mode: flat, opaque classic File Explorer appearance ---------- */
        .app.solid-mode.solid-mode.solid-mode.solid-mode.theme-dark,
        .app-scope.solid-mode.solid-mode.solid-mode.solid-mode.theme-dark {
            --solid-window: #1f1f1f;
            --solid-panel: #262626;
            --solid-sidebar: #2b2b2b;
            --solid-header: #272727;
            --solid-control: #2d2d2d;
            --solid-border: #3a3a3a;
            --solid-border-soft: #303030;
            --solid-border-strong: #555555;
            --solid-hover: #333333;
            --solid-selected: #3a3a3a;
            --solid-text: #f2f2f2;
            --solid-text-2: #b8b8b8;
            --solid-muted: #9a9a9a;
            --solid-faint: #7a7a7a;
            --solid-overlay-dim: rgba(0, 0, 0, 0.55);

            --bg: #1f1f1f;
            --glass-1: #2d2d2d;
            --glass-2: #333333;
            --glass-highlight: transparent;
            --panel: #262626;
            --panel-solid: #262626;
            --sidebar-bg: #2b2b2b;
            --hover: #333333;
            --row-hover: #333333;
            --table-head: #272727;
            --border-soft: #303030;
            --border: #3a3a3a;
            --border-strong: #555555;
            --text: #f2f2f2;
            --text-2: #b8b8b8;
            --muted: #9a9a9a;
            --faint: #7a7a7a;
            --danger: #ff7a7a;
            --success: #62d6a8;
            --warning: #ffc45c;
            --code-bg: #191919;
            --code-text: #d8d8d8;
            --ql-bg: #1f1f1f;
            --toast-bg: #262626;
            --hero-a: #262626;
            --hero-b: #262626;
            --hero-c: #262626;
            --grid-line: transparent;
            --scrollbar-thumb: #555555;
            --scrollbar-track: #1f1f1f;
            --shadow: none;
            --accent-soft: #3a3a3a;
            --accent-border: #555555;
            --accent-faint: transparent;
            --accent-shadow: transparent;
            --row-selected: #3a3a3a;
            --sel-bg: #3a3a3a;
            --sel-border: #5e5e5e;
            --sel-icon-bg: #474747;
            --sel-icon-border: #5e5e5e;
            --glow-a: transparent;
            --glow-b: transparent;
            --glow-c: transparent;
        }

        .app.solid-mode.solid-mode.solid-mode.solid-mode.theme-light,
        .app-scope.solid-mode.solid-mode.solid-mode.solid-mode.theme-light {
            --solid-window: #ffffff;
            --solid-panel: #f9f9f9;
            --solid-sidebar: #f3f3f3;
            --solid-header: #f5f5f5;
            --solid-control: #ffffff;
            --solid-border: #e1e1e1;
            --solid-border-soft: #ebebeb;
            --solid-border-strong: #bdbdbd;
            --solid-hover: #eeeeee;
            --solid-selected: #e8e8e8;
            --solid-text: #1b1b1b;
            --solid-text-2: #5a5a5a;
            --solid-muted: #6d6d6d;
            --solid-faint: #8a8a8a;
            --solid-overlay-dim: rgba(0, 0, 0, 0.30);

            --bg: #ffffff;
            --glass-1: #ffffff;
            --glass-2: #eeeeee;
            --glass-highlight: transparent;
            --panel: #f9f9f9;
            --panel-solid: #f9f9f9;
            --sidebar-bg: #f3f3f3;
            --hover: #eeeeee;
            --row-hover: #eeeeee;
            --table-head: #f5f5f5;
            --border-soft: #ebebeb;
            --border: #e1e1e1;
            --border-strong: #bdbdbd;
            --text: #1b1b1b;
            --text-2: #5a5a5a;
            --muted: #6d6d6d;
            --faint: #8a8a8a;
            --danger: #c0392b;
            --success: #1c7c54;
            --warning: #9a6200;
            --code-bg: #f5f5f5;
            --code-text: #2a2a2a;
            --ql-bg: #ffffff;
            --toast-bg: #f9f9f9;
            --hero-a: #f9f9f9;
            --hero-b: #f9f9f9;
            --hero-c: #f9f9f9;
            --grid-line: transparent;
            --scrollbar-thumb: #c1c1c1;
            --scrollbar-track: #f3f3f3;
            --shadow: none;
            --accent-soft: #e8e8e8;
            --accent-border: #bdbdbd;
            --accent-faint: transparent;
            --accent-shadow: transparent;
            --row-selected: #e8e8e8;
            --sel-bg: #e8e8e8;
            --sel-border: #bdbdbd;
            --sel-icon-bg: #d9d9d9;
            --sel-icon-border: #bdbdbd;
            --glow-a: transparent;
            --glow-b: transparent;
            --glow-c: transparent;
        }

        /* Remove glass, gradients, shadows, decorative motion and oversized radii everywhere (root + portals). */
        .app.solid-mode, .app-scope.solid-mode,
        .app.solid-mode *, .app-scope.solid-mode * {
            background-image: none !important;
            backdrop-filter: none !important;
            -webkit-backdrop-filter: none !important;
            box-shadow: none;
            text-shadow: none !important;
            filter: none !important;
            animation: none !important;
            transition: none !important;
            border-radius: 2px;
        }
        .app.solid-mode .bg-layer, .app-scope.solid-mode .bg-layer,
        .app.solid-mode .bg-backdrop, .app-scope.solid-mode .bg-backdrop,
        .app.solid-mode .hero-visual, .app-scope.solid-mode .hero-visual { display: none; }

        /* Flat dimmed backdrops; dialogs, drawers and utility panels are opaque solid surfaces. */
        .cmdk-backdrop.solid-mode, .ql-backdrop.solid-mode, .modal-backdrop.solid-mode,
        .settings-backdrop.solid-mode, .tc-backdrop.solid-mode, .hist-backdrop.solid-mode {
            background-color: var(--solid-overlay-dim); backdrop-filter: none;
        }
        .ctx-backdrop.solid-mode { background-color: transparent; }
        .app.solid-mode .settings-drawer, .app-scope.solid-mode .settings-drawer,
        .app.solid-mode .modal, .app-scope.solid-mode .modal,
        .app.solid-mode .cmdk-panel, .app-scope.solid-mode .cmdk-panel,
        .app.solid-mode .ql-window, .app-scope.solid-mode .ql-window,
        .app.solid-mode .tc-panel, .app-scope.solid-mode .tc-panel,
        .app.solid-mode .hist-panel, .app-scope.solid-mode .hist-panel,
        .app.solid-mode .ctx-menu, .app-scope.solid-mode .ctx-menu,
        .app.solid-mode .toast, .app-scope.solid-mode .toast,
        .app.solid-mode .drag-ghost, .app-scope.solid-mode .drag-ghost {
            background-color: var(--solid-panel); border-color: var(--solid-border-strong); border-radius: 6px;
        }
        .solid-mode .ql-body { background-color: var(--solid-window); }
        .solid-mode .ql-head, .solid-mode .cmdk-head, .solid-mode .tc-head, .solid-mode .hist-head,
        .solid-mode .settings-head, .solid-mode .ql-foot, .solid-mode .cmdk-foot, .solid-mode .tc-foot,
        .solid-mode .hist-foot, .solid-mode .settings-foot, .solid-mode .tc-row, .solid-mode .hist-row,
        .solid-mode .set-section, .solid-mode .theme-preview {
            background-color: var(--solid-header); border-color: var(--solid-border);
        }
        .solid-mode .tc-row, .solid-mode .hist-row, .solid-mode .set-section,
        .solid-mode .theme-preview { background-color: var(--solid-control); border-radius: 4px; }
        .app.solid-mode .settings-nav, .app-scope.solid-mode .settings-nav { border-right-color: var(--solid-border); }
        .app.solid-mode .settings-nav-item.is-active, .app-scope.solid-mode .settings-nav-item.is-active { background-color: var(--solid-selected); border-color: var(--solid-border-strong); box-shadow: none; }
        .app.solid-mode .settings-nav-icon, .app-scope.solid-mode .settings-nav-icon { background-color: var(--solid-control); border-color: var(--solid-border); }
        .app.solid-mode .settings-nav-item.is-active .settings-nav-icon, .app-scope.solid-mode .settings-nav-item.is-active .settings-nav-icon { background-color: var(--solid-selected); border-color: var(--solid-border-strong); color: var(--solid-text); }
        .app.solid-mode .settings-category-intro, .app-scope.solid-mode .settings-category-intro { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .settings-category-orb, .app-scope.solid-mode .settings-category-orb { background-color: var(--solid-selected); border-color: var(--solid-border-strong); border-radius: 4px; color: var(--solid-text); }
        .app.solid-mode .settings-nav-hint, .app-scope.solid-mode .settings-nav-hint { border-color: var(--solid-border); }
        .app.solid-mode .side-recent-row.is-active, .app-scope.solid-mode .side-recent-row.is-active { background-color: var(--solid-selected); border-color: var(--solid-border-strong); box-shadow: none; }
        .app.solid-mode .side-recent-icon, .app-scope.solid-mode .side-recent-icon { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .fav-tile, .app-scope.solid-mode .fav-tile { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .fav-tile.is-active, .app-scope.solid-mode .fav-tile.is-active { background-color: var(--solid-selected); border-color: var(--solid-border-strong); box-shadow: none; }

        /* Classic Explorer chrome: flat title bar, sidebar, file card, toolbar and status bar with thin separators. */
        .app.solid-mode .titlebar, .app-scope.solid-mode .titlebar { background-color: var(--solid-header); border-bottom: 1px solid var(--solid-border); }
        .app.solid-mode .sidebar, .app-scope.solid-mode .sidebar { background-color: var(--solid-sidebar); border-right: 1px solid var(--solid-border); }
        .app.solid-mode .sidebar-foot, .app-scope.solid-mode .sidebar-foot { background-color: var(--solid-header); border-top: 1px solid var(--solid-border); }
        .app.solid-mode .main-area, .app-scope.solid-mode .main-area { background-color: var(--solid-window); }
        .app.solid-mode .toolbar, .app-scope.solid-mode .toolbar { background-color: transparent; border-bottom: 1px solid var(--solid-border-soft); }
        .app.solid-mode .statusbar, .app-scope.solid-mode .statusbar { background-color: var(--solid-header); border-top: 1px solid var(--solid-border); padding: 0 8px; }
        .app.solid-mode .file-card, .app-scope.solid-mode .file-card,
        .app.solid-mode .preview-pane, .app-scope.solid-mode .preview-pane {
            background-color: var(--solid-panel); border-color: var(--solid-border); border-radius: 4px;
        }
        .app.solid-mode .file-head, .app-scope.solid-mode .file-head,
        .app.solid-mode .icons-head, .app-scope.solid-mode .icons-head,
        .app.solid-mode .column-pane-head, .app-scope.solid-mode .column-pane-head {
            background-color: var(--solid-header); border-bottom-color: var(--solid-border);
        }
        .app.solid-mode .file-scroll, .app-scope.solid-mode .file-scroll { padding: 2px 0 5px 0; }
        .app.solid-mode .file-row, .app-scope.solid-mode .file-row { height: 34px; margin: 0 4px 1px 4px; padding: 0 10px; border-radius: 2px; }
        .app.solid-mode.density-compact .file-row, .app-scope.solid-mode.density-compact .file-row { height: 30px; margin: 0 4px 1px 4px; padding: 0 10px; }
        .app.solid-mode .column-pane.is-child, .app-scope.solid-mode .column-pane.is-child { background-color: var(--solid-window); }
        .app.solid-mode .column-row, .app-scope.solid-mode .column-row { height: 34px; border-radius: 2px; }
        .app.solid-mode .list-item, .app-scope.solid-mode .list-item { border-radius: 2px; }
        .app.solid-mode .icon-card, .app-scope.solid-mode .icon-card,
        .app.solid-mode .photo-card, .app-scope.solid-mode .photo-card { border-radius: 4px; }
        .app.solid-mode .home-hero, .app-scope.solid-mode .home-hero { background-color: var(--solid-panel); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .hero-copy, .app-scope.solid-mode .hero-copy { width: 100%; }
        .app.solid-mode .stat, .app-scope.solid-mode .stat,
        .app.solid-mode .home-card, .app-scope.solid-mode .home-card { background-color: var(--solid-panel); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .search-banner, .app-scope.solid-mode .search-banner,
        .app.solid-mode .library-banner, .app-scope.solid-mode .library-banner { background-color: var(--solid-header); }

        /* Flat controls, inputs and segmented toggles. */
        .app.solid-mode .btn, .app-scope.solid-mode .btn { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .btn:hover, .app-scope.solid-mode .btn:hover { background-color: var(--solid-hover); border-color: var(--solid-border-strong); }
        .app.solid-mode .btn.primary, .app-scope.solid-mode .btn.primary,
        .app.solid-mode .btn.primary.disabled:hover, .app-scope.solid-mode .btn.primary.disabled:hover {
            background-color: var(--accent); background-image: none; border-color: var(--accent); color: var(--accent-ink);
        }
        .app.solid-mode .btn.primary:hover, .app-scope.solid-mode .btn.primary:hover { background-color: var(--accent-hover); border-color: var(--accent-hover); color: var(--accent-ink); }
        .app.solid-mode .btn.danger-solid, .app-scope.solid-mode .btn.danger-solid,
        .app.solid-mode .btn.danger-solid.disabled:hover, .app-scope.solid-mode .btn.danger-solid.disabled:hover {
            background-color: #c53030; background-image: none; border-color: #c53030; color: #ffffff; border-radius: 4px;
        }
        .app.solid-mode .btn.danger-solid:hover, .app-scope.solid-mode .btn.danger-solid:hover {
            background-color: #cf3c3c; border-color: #cf3c3c; color: #ffffff;
        }
        .app.solid-mode .btn.ghost, .app-scope.solid-mode .btn.ghost { background-color: transparent; border-color: transparent; }
        .app.solid-mode .btn.danger, .app-scope.solid-mode .btn.danger { background-color: var(--solid-control); border-color: var(--solid-border); color: var(--danger); }
        .app.solid-mode .seg, .app-scope.solid-mode .seg,
        .app.solid-mode .theme-seg, .app-scope.solid-mode .theme-seg,
        .app.solid-mode .settings-seg, .app-scope.solid-mode .settings-seg { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .app.solid-mode .search-box, .app-scope.solid-mode .search-box,
        .app.solid-mode .breadcrumbs, .app-scope.solid-mode .breadcrumbs,
        .app.solid-mode .address-wrap, .app-scope.solid-mode .address-wrap,
        .app.solid-mode .cmdk-trigger, .app-scope.solid-mode .cmdk-trigger,
        .app.solid-mode .title-nav, .app-scope.solid-mode .title-nav,
        .app.solid-mode .theme-hex-input, .app-scope.solid-mode .theme-hex-input,
        .app.solid-mode .theme-backdrop-input, .app-scope.solid-mode .theme-backdrop-input,
        .app.solid-mode .lib-input, .app-scope.solid-mode .lib-input,
        .app.solid-mode .ql-find-input, .app-scope.solid-mode .ql-find-input,
        .app.solid-mode .modal-input, .app-scope.solid-mode .modal-input {
            background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px;
        }
        .app.solid-mode .address-wrap, .app-scope.solid-mode .address-wrap { border-color: var(--accent); }
        .app.solid-mode .search-box:focus-within, .app-scope.solid-mode .search-box:focus-within,
        .app.solid-mode .quick-search-head:focus-within, .app-scope.solid-mode .quick-search-head:focus-within,
        .app.solid-mode .theme-hex-input:focus, .app-scope.solid-mode .theme-hex-input:focus,
        .app.solid-mode .theme-backdrop-input:focus, .app-scope.solid-mode .theme-backdrop-input:focus,
        .app.solid-mode .lib-input:focus, .app-scope.solid-mode .lib-input:focus,
        .app.solid-mode .ql-find-input:focus, .app-scope.solid-mode .ql-find-input:focus,
        .app.solid-mode .modal-input:focus, .app-scope.solid-mode .modal-input:focus { border-color: var(--accent); }

        /* Simple type icons: drop colored tone tiles, keep the icon glyphs. */
        .app.solid-mode .file-icon, .app-scope.solid-mode .file-icon,
        .app.solid-mode .list-icon, .app-scope.solid-mode .list-icon,
        .app.solid-mode .column-row-icon, .app-scope.solid-mode .column-row-icon,
        .app.solid-mode .icon-thumb, .app-scope.solid-mode .icon-thumb,
        .app.solid-mode .photo-thumb, .app-scope.solid-mode .photo-thumb,
        .app.solid-mode .fav-icon, .app-scope.solid-mode .fav-icon,
        .app.solid-mode .library-nav-icon, .app-scope.solid-mode .library-nav-icon,
        .app.solid-mode .quick-card-icon, .app-scope.solid-mode .quick-card-icon,
        .app.solid-mode .recent-icon, .app-scope.solid-mode .recent-icon,
        .app.solid-mode .stat-icon, .app-scope.solid-mode .stat-icon,
        .app.solid-mode .tab-icon, .app-scope.solid-mode .tab-icon,
        .app.solid-mode .drive-icon, .app-scope.solid-mode .drive-icon { background-color: transparent; border-color: transparent; }

        /* Flat preview surfaces and progress fills (gradient fallbacks). */
        .app.solid-mode .preview-media, .app-scope.solid-mode .preview-media,
        .app.solid-mode .preview-media-hero, .app-scope.solid-mode .preview-media-hero,
        .app.solid-mode .preview-archive-head, .app-scope.solid-mode .preview-archive-head,
        .app.solid-mode .preview-folder-hero, .app-scope.solid-mode .preview-folder-hero,
        .app.solid-mode .preview-folder-tile, .app-scope.solid-mode .preview-folder-tile,
        .app.solid-mode .preview-empty-orb, .app-scope.solid-mode .preview-empty-orb { background-color: var(--solid-header); border-color: var(--solid-border-soft); border-radius: 4px; }
        .app.solid-mode .preview-media-badge, .app-scope.solid-mode .preview-media-badge { background-color: #1f1f1f; border-color: #3a3a3a; color: #f2f2f2; }
        .app.solid-mode .drive-fill, .app-scope.solid-mode .drive-fill,
        .app.solid-mode .update-progress-fill, .app-scope.solid-mode .update-progress-fill,
        .app.solid-mode .tc-fill, .app-scope.solid-mode .tc-fill,
        .app.solid-mode .theme-preview-accent, .app-scope.solid-mode .theme-preview-accent { background-color: var(--accent); }
        .app.solid-mode .drive-fill.is-full, .app-scope.solid-mode .drive-fill.is-full { background-color: #d9534f; }
        .app.solid-mode .tc-row.status-paused .tc-fill, .app-scope.solid-mode .tc-row.status-paused .tc-fill { background-color: var(--warning); }
        .app.solid-mode .tc-track.is-indeterminate .tc-fill, .app-scope.solid-mode .tc-track.is-indeterminate .tc-fill { background-color: var(--solid-border-strong); }
        .solid-mode .theme-preset-swatch { background-color: var(--solid-border); }
        .solid-mode .theme-preset-swatch.preset-swatch-classic { background-color: #2f6f7a; }
        .solid-mode .theme-preset-swatch.preset-swatch-midnight { background-color: #26336b; }
        .solid-mode .theme-preset-swatch.preset-swatch-forest { background-color: #2f6a4f; }
        .solid-mode .theme-preset-swatch.preset-swatch-sunset { background-color: #8a4a44; }
        .solid-mode .theme-preset-swatch.preset-swatch-mono { background-color: #55585f; }
        .solid-mode .theme-preset-swatch.preset-swatch-minimal { background-color: #b9b7b2; }
        .solid-mode .theme-accent-swatch-custom .accent-dot { background-color: var(--accent); }

        /* Calm solid selection: opaque neutral tint + thin border; only active sidebar rows keep a 2px accent rail. */
        .app.solid-mode .file-row.is-selected, .app-scope.solid-mode .file-row.is-selected,
        .app.solid-mode .column-row.is-selected, .app-scope.solid-mode .column-row.is-selected,
        .app.solid-mode .list-item.is-selected, .app-scope.solid-mode .list-item.is-selected,
        .app.solid-mode .icon-card.is-selected, .app-scope.solid-mode .icon-card.is-selected,
        .app.solid-mode .photo-card.is-selected, .app-scope.solid-mode .photo-card.is-selected,
        .app.solid-mode .cmdk-item.is-active, .app-scope.solid-mode .cmdk-item.is-active,
        .app.solid-mode .quick-search-row.is-active, .app-scope.solid-mode .quick-search-row.is-active,
        .app.solid-mode .theme-preview-row.is-selected, .app-scope.solid-mode .theme-preview-row.is-selected,
        .app.solid-mode .theme-preset-card.is-active, .app-scope.solid-mode .theme-preset-card.is-active,
        .app.solid-mode .accent-swatch.is-active, .app-scope.solid-mode .accent-swatch.is-active,
        .app.solid-mode .fav-tile.is-active, .app-scope.solid-mode .fav-tile.is-active {
            background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: none;
        }
        .app.solid-mode .side-home.is-active, .app-scope.solid-mode .side-home.is-active,
        .app.solid-mode .tab-row.is-active, .app-scope.solid-mode .tab-row.is-active,
        .app.solid-mode .pinned-row.is-active, .app-scope.solid-mode .pinned-row.is-active,
        .app.solid-mode .drive-row.is-active, .app-scope.solid-mode .drive-row.is-active,
        .app.solid-mode .library-nav-row.is-active, .app-scope.solid-mode .library-nav-row.is-active {
            background-color: var(--sel-bg); border-color: var(--sel-border); box-shadow: inset 2px 0 0 var(--accent);
        }

        /* ---------- AI integration & MCP settings ---------- */
        .agent-section { gap: 9px; padding-bottom: 12px; }
        .agent-section-head { align-items: center; padding-bottom: 0; flex-wrap: wrap; gap: 7px; }
        .agent-section-desc { padding: 0 2px 2px 2px; }
        .agent-apply-all { margin-left: auto; white-space: nowrap; }
        .agent-section-head .btn { white-space: nowrap; }
        .agent-card { display: flex; flex-direction: column; gap: 6px; padding: 9px 10px 10px 10px; border-radius: 13px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .agent-card.is-error { border-color: rgba(255, 117, 117, 0.28); }
        .agent-card-head { display: flex; align-items: center; gap: 8px; min-width: 0; flex-wrap: wrap; }
        .agent-card-icon { width: 28px; height: 28px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .agent-card-title-wrap { flex: 1 1 200px; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .agent-card-title-line { display: flex; align-items: center; gap: 6px; min-width: 0; flex-wrap: wrap; }
        .agent-card-title { font-size: 12px; font-weight: 800; color: var(--text); white-space: nowrap; }
        .agent-card-desc { font-size: 10px; line-height: 15px; color: var(--muted); }
        .agent-card-actions { display: flex; align-items: center; gap: 5px; flex-shrink: 0; flex-wrap: wrap; }
        .agent-card-actions .btn { height: 26px; padding: 0 9px; white-space: nowrap; }
        .agent-badge { display: inline-flex; align-items: center; padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--muted); font-size: 9px; font-weight: 700; white-space: nowrap; }
        .agent-badge.is-configured { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .agent-badge.is-needsupdate { color: #f5b45a; border-color: rgba(245, 180, 90, 0.34); background-color: rgba(245, 180, 90, 0.12); }
        .agent-badge.is-error { color: var(--danger); border-color: rgba(255, 117, 117, 0.34); background-color: rgba(255, 117, 117, 0.10); }
        .agent-badge.is-notinstalled { color: var(--faint); }
        .agent-status-text { padding: 0 2px; }
        .agent-paths { display: flex; flex-direction: column; gap: 2px; padding: 5px 7px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .agent-path { font-family: "Cascadia Mono", Consolas, monospace; font-size: 9.5px; line-height: 14px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; direction: ltr; }
        .agent-snippet-wrap { display: flex; flex-direction: column; gap: 4px; }
        .agent-snippet-hint { padding: 0 2px; }
        .agent-snippet { display: block; padding: 7px 8px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); font-family: "Cascadia Mono", Consolas, monospace; font-size: 9.5px; line-height: 14px; white-space: pre-wrap; word-break: break-all; }
        .density-compact .agent-card { padding: 7px 8px 8px 8px; gap: 5px; }
        .solid-mode .agent-card, .solid-mode .agent-paths, .solid-mode .agent-snippet { border-radius: 4px; }
        .solid-mode .agent-card { background-color: var(--solid-control); border-color: var(--solid-border); }

        /* ---------- MCP permission & audit controls ---------- */
        .mcp-policy-card { gap: 8px; }
        .mcp-policy-head { align-items: flex-start; }
        .mcp-policy-note { padding: 0; }
        .switch.disabled { opacity: 0.38; cursor: default; }
        .mcp-toggle-row { display: flex; align-items: center; gap: 10px; padding: 7px 2px 0 2px; border-top: 1px solid var(--border-soft); }
        .mcp-toggle-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .mcp-toggle-title { font-size: 11.5px; font-weight: 700; color: var(--text); }
        .mcp-toggle-title.is-disabled { color: var(--muted); }
        .mcp-roots { display: flex; flex-direction: column; gap: 5px; padding-top: 8px; border-top: 1px solid var(--border-soft); }
        .mcp-roots-head { display: flex; align-items: baseline; gap: 6px; }
        .mcp-roots-title { font-size: 11.5px; font-weight: 700; color: var(--text); }
        .mcp-roots-count { font-size: 9.5px; font-weight: 700; color: var(--faint); }
        .mcp-roots-desc { padding: 0; }
        .mcp-roots-list { display: flex; flex-direction: column; gap: 3px; }
        .mcp-root-row { min-height: 28px; display: flex; align-items: center; gap: 7px; padding: 2px 4px 2px 7px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .mcp-root-icon { flex-shrink: 0; color: var(--muted); display: flex; align-items: center; }
        .mcp-root-path { flex: 1; min-width: 0; font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; direction: ltr; }
        .mcp-root-remove { width: 22px; height: 22px; border-radius: 7px; flex-shrink: 0; color: var(--muted); }
        .mcp-root-remove:hover { color: var(--danger); background-color: var(--hover); }
        .mcp-empty { padding: 5px 6px; border-radius: 8px; border: 1px dashed var(--border-soft); font-size: 10.5px; color: var(--muted); }
        .mcp-root-add-row { display: flex; align-items: center; gap: 6px; flex-wrap: nowrap; }
        .mcp-root-input { flex: 1; min-width: 0; height: 30px; padding: 0 9px; border-radius: 9px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text); font-size: 11px; }
        .mcp-root-input:focus, .mcp-root-input:focus-visible { outline: none; border-color: var(--accent); box-shadow: none; }
        .mcp-root-add, .mcp-roots-clear { flex-shrink: 0; height: 28px; white-space: nowrap; }
        .mcp-error { padding: 0 2px; font-size: 10.5px; line-height: 15px; color: var(--danger); white-space: normal; }
        .mcp-hint { padding: 0; font-size: 10px; line-height: 15px; }
        .mcp-command-row, .mcp-ledger-row { display: flex; align-items: center; gap: 7px; padding: 6px 7px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .mcp-command-label { flex-shrink: 0; font-size: 10px; font-weight: 700; color: var(--muted); white-space: nowrap; }
        .mcp-command-text { flex: 1; min-width: 0; font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; direction: ltr; }
        .mcp-copy-btn { flex-shrink: 0; height: 24px; padding: 0 7px; white-space: nowrap; }
        .solid-mode .mcp-root-row, .solid-mode .mcp-command-row, .solid-mode .mcp-ledger-row { border-radius: 4px; background-color: var(--solid-control); border-color: var(--solid-border); }
        .solid-mode .mcp-root-input { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .solid-mode .mcp-root-input:focus { border-color: var(--accent); }
        .solid-mode .mcp-root-remove { border-radius: 4px; }
        .solid-mode .mcp-root-remove:hover { background-color: var(--solid-hover); }
        .mcp-clients { display: flex; flex-direction: column; gap: 5px; padding-top: 8px; border-top: 1px solid var(--border-soft); }
        .mcp-clients-head { display: flex; align-items: baseline; gap: 6px; }
        .mcp-clients-title { font-size: 11.5px; font-weight: 700; color: var(--text); }
        .mcp-clients-count { font-size: 9.5px; font-weight: 700; color: var(--faint); }
        .mcp-clients-list { display: flex; flex-direction: column; gap: 3px; }
        .mcp-client-row { min-height: 28px; display: flex; align-items: center; gap: 7px; padding: 2px 4px 2px 7px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .mcp-client-label { flex: 1; min-width: 0; font-size: 10.5px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .mcp-client-fields { display: flex; flex-direction: column; gap: 5px; }
        .mcp-client-fields .mcp-root-input { width: 100%; flex: none; box-sizing: border-box; }
        .solid-mode .mcp-client-row { border-radius: 4px; background-color: var(--solid-control); border-color: var(--solid-border); }
        /* ---------- AI Activity (v0.17) ---------- */
        .agent-activity-backdrop { position: fixed; left: 0; top: 0; right: 0; bottom: 0; z-index: 47; display: flex; align-items: center; justify-content: center; padding: 24px; background-color: rgba(2, 8, 12, 0.58); backdrop-filter: blur(12px); }
        .agent-activity-panel { width: 920px; max-width: 94vw; max-height: 86vh; display: flex; flex-direction: column; overflow: hidden; border-radius: 20px; border: 1px solid var(--border-strong); background-color: var(--panel-solid); box-shadow: 0 30px 100px rgba(0, 0, 0, 0.58); outline: none; }
        .aa-head { min-height: 64px; flex-shrink: 0; display: flex; align-items: center; gap: 10px; padding: 10px 12px 10px 16px; border-bottom: 1px solid var(--border-soft); flex-wrap: wrap; }
        .aa-head-icon { width: 38px; height: 38px; border-radius: 12px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--accent-soft); border: 1px solid var(--accent-border); color: var(--accent); }
        .aa-head-text { min-width: 0; flex: 1 1 220px; display: flex; flex-direction: column; gap: 3px; }
        .aa-title { font-size: 15px; line-height: 20px; font-weight: 800; color: var(--text); white-space: nowrap; }
        .aa-sub { font-size: 10.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-head-actions { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
        .aa-periods { display: flex; align-items: center; gap: 2px; padding: 2px; border-radius: 10px; border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-shrink: 0; }
        .aa-period-btn { height: 26px; padding: 0 9px; font-size: 10.5px; border-color: transparent; background-color: transparent; white-space: nowrap; }
        .aa-period-btn:hover { border-color: var(--border-soft); background-color: var(--glass-2); }
        .aa-period-btn.is-active { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); font-weight: 700; }
        .aa-head-btn { height: 28px; padding: 0 10px; font-size: 10.5px; gap: 5px; white-space: nowrap; }
        .aa-icon-btn { width: 30px; height: 30px; border-radius: 9px; }
        .aa-icon-btn.is-loading { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); opacity: 0.8; }
        .aa-icon-danger:hover { color: var(--danger); border-color: rgba(255, 127, 127, 0.34); background-color: rgba(255, 127, 127, 0.10); }
        .aa-icon-danger.disabled:hover { color: var(--text-2); background-color: transparent; }
        .aa-close { width: 30px; height: 30px; border-radius: 9px; }
        .aa-body { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: column; gap: 12px; padding: 12px 14px 14px 14px; }
        .aa-cards { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
        .aa-card { min-width: 0; display: flex; flex-direction: column; gap: 3px; padding: 10px 12px; border-radius: 14px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .aa-card-top { display: flex; align-items: center; justify-content: space-between; gap: 6px; }
        .aa-card-label { font-size: 10px; font-weight: 700; letter-spacing: 0.3px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-card-icon { flex-shrink: 0; color: var(--accent); opacity: 0.85; display: flex; align-items: center; }
        .aa-card-value { font-size: 19px; line-height: 24px; font-weight: 800; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-card-sub { font-size: 9.5px; line-height: 14px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-section { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
        .aa-section-head { display: flex; align-items: center; gap: 7px; padding: 4px 4px 2px 4px; min-width: 0; }
        .aa-section-title { font-size: 10.5px; font-weight: 800; letter-spacing: 0.6px; color: var(--text-2); white-space: nowrap; }
        .aa-section-count { flex-shrink: 0; padding: 1px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-1); color: var(--text-2); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .aa-section-hint { margin-left: auto; flex-shrink: 0; font-size: 9.5px; color: var(--faint); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-timeline { height: 46px; flex-shrink: 0; display: flex; align-items: flex-end; gap: 2px; padding: 6px 8px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); }
        .aa-bar-wrap { flex: 1; min-width: 2px; height: 100%; display: flex; align-items: flex-end; }
        .aa-bar { width: 100%; min-height: 2px; border-radius: 2px; background-color: var(--accent); }
        .aa-bar.is-empty { background-color: var(--border-soft); opacity: 0.7; }
        .aa-bar.has-issues { background-color: var(--danger); }
        .aa-agent-list { display: flex; flex-direction: column; gap: 6px; }
        .aa-agent-row { display: flex; align-items: flex-start; gap: 10px; padding: 10px 12px; border-radius: 13px; border: 1px solid var(--border-soft); background-color: var(--glass-1); min-width: 0; }
        .aa-agent-row:hover { border-color: var(--border); }
        .aa-agent-icon { width: 31px; height: 31px; border-radius: 10px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); }
        .aa-agent-main { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 5px; }
        .aa-agent-top { display: flex; align-items: center; gap: 7px; min-width: 0; flex-wrap: wrap; }
        .aa-agent-name { font-size: 12px; line-height: 17px; font-weight: 800; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
        .aa-pill { flex-shrink: 0; padding: 2px 7px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); font-size: 9.5px; font-weight: 700; white-space: nowrap; }
        .aa-agent-calls { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .aa-agent-chips { display: flex; align-items: center; gap: 4px 5px; flex-wrap: wrap; }
        .aa-agent-chip { padding: 1px 6px; border-radius: 999px; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); font-size: 9.5px; line-height: 15px; font-weight: 600; white-space: nowrap; }
        .aa-agent-chip.is-zero { color: var(--faint); background-color: transparent; opacity: 0.78; }
        .aa-agent-meta { font-size: 9.5px; line-height: 14px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-empty { display: flex; flex-direction: column; align-items: center; gap: 6px; padding: 26px 18px 24px 18px; text-align: center; border-radius: 15px; border: 1px dashed var(--border-soft); background-color: var(--glass-1); }
        .aa-empty-compact { padding: 16px 14px 15px 14px; gap: 4px; }
        .aa-empty-icon { color: var(--accent); opacity: 0.9; }
        .aa-empty-title { font-size: 12.5px; font-weight: 700; color: var(--text); }
        .aa-empty-sub { max-width: 520px; font-size: 10.5px; line-height: 17px; color: var(--muted); white-space: normal; }
        .aa-empty-compact .aa-empty-title { font-size: 11.5px; }
        .aa-empty-compact .aa-empty-sub { font-size: 10px; line-height: 15px; }
        .aa-loading { display: flex; flex-direction: column; align-items: center; gap: 6px; padding: 34px 18px 30px 18px; text-align: center; border-radius: 15px; border: 1px dashed var(--border-soft); background-color: var(--glass-1); }
        .aa-loading-icon { color: var(--accent); }
        .aa-error-banner { flex-shrink: 0; padding: 8px 10px; border-radius: 10px; border: 1px solid rgba(255, 127, 127, 0.32); background-color: rgba(255, 127, 127, 0.10); color: var(--danger); }
        .aa-error-text { font-size: 10.5px; line-height: 16px; color: var(--danger); white-space: normal; word-break: break-word; }
        .aa-recent-list { display: flex; flex-direction: column; gap: 5px; }
        .aa-entry-row { display: flex; align-items: flex-start; gap: 9px; padding: 8px 10px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); min-width: 0; }
        .aa-entry-row:hover { border-color: var(--border); }
        .aa-entry-icon { width: 27px; height: 27px; border-radius: 9px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; border: 1px solid var(--border-soft); background-color: var(--glass-2); color: var(--text-2); }
        .aa-entry-row.status-success .aa-entry-icon { color: var(--success); }
        .aa-entry-row.status-failed .aa-entry-icon { color: var(--danger); border-color: rgba(255, 127, 127, 0.32); background-color: rgba(255, 127, 127, 0.10); }
        .aa-entry-row.status-blocked .aa-entry-icon { color: var(--warning); border-color: rgba(255, 196, 92, 0.32); background-color: rgba(255, 196, 92, 0.10); }
        .aa-entry-row.status-dryrun .aa-entry-icon { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .aa-entry-main { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
        .aa-entry-top { display: flex; align-items: center; gap: 6px; min-width: 0; flex-wrap: wrap; }
        .aa-entry-time { flex-shrink: 0; font-family: "Cascadia Mono", Consolas, monospace; font-size: 9.5px; color: var(--faint); white-space: nowrap; }
        .aa-entry-client { flex-shrink: 0; padding: 1px 6px; border-radius: 999px; border: 1px solid var(--accent-border); background-color: var(--accent-soft); color: var(--accent); font-size: 9.5px; font-weight: 700; line-height: 14px; white-space: nowrap; }
        .aa-entry-tool { min-width: 0; font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-entry-cat { flex-shrink: 0; font-size: 9.5px; color: var(--muted); white-space: nowrap; }
        .aa-entry-status.aa-status-success { color: var(--success); border-color: rgba(82, 224, 181, 0.32); }
        .aa-entry-status.aa-status-failed { color: var(--danger); border-color: rgba(255, 127, 127, 0.32); }
        .aa-entry-status.aa-status-blocked { color: var(--warning); border-color: rgba(255, 196, 92, 0.32); }
        .aa-entry-status.aa-status-dryrun { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .aa-entry-duration { margin-left: auto; flex-shrink: 0; font-size: 9.5px; color: var(--muted); white-space: nowrap; }
        .aa-entry-query { font-size: 10.5px; line-height: 15px; color: var(--text-2); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-entry-path { font-family: "Cascadia Mono", Consolas, monospace; font-size: 9.5px; line-height: 14px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-entry-meta { font-size: 9.5px; line-height: 14px; color: var(--faint); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .aa-entry-error { font-size: 9.5px; line-height: 14px; color: var(--danger); white-space: normal; word-break: break-word; }
        .aa-foot { min-height: 38px; flex-shrink: 0; display: flex; align-items: center; gap: 12px; padding: 0 16px; border-top: 1px solid var(--border-soft); background-color: var(--glass-1); overflow: hidden; }
        .aa-foot-hint { font-size: 9.5px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; min-width: 0; }
        .aa-foot-path { flex: 0 1 auto; font-family: "Cascadia Mono", Consolas, monospace; font-size: 9px; color: var(--faint); }
        .aa-foot-key { flex-shrink: 0; font-weight: 700; color: var(--text-2); }
        .density-compact .aa-body { gap: 9px; padding: 9px 10px 10px 10px; }
        .density-compact .aa-card { padding: 8px 10px; gap: 2px; }
        .density-compact .aa-card-value { font-size: 16px; line-height: 21px; }
        .density-compact .aa-agent-row, .density-compact .aa-entry-row { padding: 7px 9px; }
        .agent-activity-backdrop.solid-mode { background-color: var(--solid-overlay-dim); backdrop-filter: none; }
        .app.solid-mode .agent-activity-panel, .app-scope.solid-mode .agent-activity-panel,
        .solid-mode .agent-activity-panel { background-color: var(--solid-panel); border-color: var(--solid-border-strong); border-radius: 6px; }
        .app.solid-mode .aa-head, .app-scope.solid-mode .aa-head,
        .app.solid-mode .aa-foot, .app-scope.solid-mode .aa-foot,
        .solid-mode .aa-head, .solid-mode .aa-foot { background-color: var(--solid-header); border-color: var(--solid-border); }
        .app.solid-mode .aa-card, .app-scope.solid-mode .aa-card,
        .app.solid-mode .aa-agent-row, .app-scope.solid-mode .aa-agent-row,
        .app.solid-mode .aa-entry-row, .app-scope.solid-mode .aa-entry-row,
        .app.solid-mode .aa-empty, .app-scope.solid-mode .aa-empty,
        .app.solid-mode .aa-loading, .app-scope.solid-mode .aa-loading,
        .app.solid-mode .aa-timeline, .app-scope.solid-mode .aa-timeline,
        .app.solid-mode .aa-periods, .app-scope.solid-mode .aa-periods,
        .solid-mode .aa-card, .solid-mode .aa-agent-row, .solid-mode .aa-entry-row,
        .solid-mode .aa-empty, .solid-mode .aa-loading, .solid-mode .aa-timeline,
        .solid-mode .aa-periods { background-color: var(--solid-control); border-color: var(--solid-border); border-radius: 4px; }
        .solid-mode .aa-period-btn.is-active { background-color: var(--solid-header); border-color: var(--solid-border-strong); color: var(--accent); }
        .solid-mode .aa-bar { border-radius: 0; }
        .broker-health-row { display: flex; align-items: center; gap: 8px; padding: 7px 10px; border-radius: 11px; border: 1px solid var(--border-soft); background-color: var(--glass-1); flex-wrap: wrap; }
        .broker-health-icon { width: 24px; height: 24px; border-radius: 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; background-color: var(--glass-2); color: var(--muted); }
        .broker-health-row.is-running .broker-health-icon { color: var(--accent); background-color: var(--accent-soft); }
        .broker-health-main { flex: 1 1 200px; min-width: 0; display: flex; flex-direction: column; gap: 1px; }
        .broker-health-title { font-size: 11px; font-weight: 700; color: var(--text); }
        .broker-health-message { padding: 0; }
        .broker-health-badge.is-running, .agent-doctor-badge.is-healthy { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .broker-health-badge.is-notrunning, .broker-health-badge.is-disabled, .agent-doctor-badge.is-notconfigured, .agent-doctor-badge.is-notinstalled { color: var(--muted); }
        .broker-health-badge.is-unknown, .agent-doctor-badge.is-stale, .agent-doctor-badge.is-needsrepair { color: #f5b45a; border-color: rgba(245, 180, 90, 0.34); background-color: rgba(245, 180, 90, 0.12); }
        .broker-health-badge.is-unknown, .broker-health-row.is-unknown .broker-health-icon, .agent-doctor-badge.is-error { color: var(--danger); border-color: rgba(255, 117, 117, 0.34); background-color: rgba(255, 117, 117, 0.10); }
        .agent-doctor { display: flex; flex-direction: column; gap: 3px; padding: 5px 7px; border-radius: 8px; border: 1px solid var(--border-soft); background-color: var(--glass-2); }
        .agent-doctor-line { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
        .agent-doctor-message { padding: 0; }
        .agent-backup-info { font-size: 9.5px; color: var(--muted); }
        /* ---------- v0.18 index diagnostics (quick search line + settings section) ---------- */
        .quick-search-index-detail { flex-basis: 100%; min-width: 0; display: flex; align-items: center; gap: 6px; font-size: 10px; line-height: 1.45; color: var(--muted); white-space: normal; }
        .quick-search-index-detail-text { min-width: 0; color: var(--muted); white-space: normal; overflow-wrap: anywhere; }
        .quick-search-index-badge { flex: none; display: inline-flex; align-items: center; height: 16px; padding: 0 6px; border-radius: 999px; border: 1px solid var(--border); background-color: var(--glass-1); color: var(--accent); font-size: 9px; line-height: 14px; font-weight: 800; white-space: nowrap; }
        .index-diag-card { display: flex; flex-direction: column; gap: 4px; padding: 9px 10px; border-radius: 12px; border: 1px solid var(--border-soft); background-color: var(--glass-1); min-width: 0; }
        .index-diag-worker-head { display: flex; align-items: center; gap: 8px; min-width: 0; flex-wrap: wrap; }
        .index-diag-worker-title { font-size: 11px; font-weight: 800; color: var(--text); white-space: nowrap; }
        .index-diag-worker-mode { font-size: 11px; font-weight: 700; color: var(--accent); white-space: normal; overflow-wrap: anywhere; }
        .index-diag-worker-meta { font-size: 10px; line-height: 15px; color: var(--muted); white-space: normal; overflow-wrap: anywhere; }
        .index-diag-error { font-size: 10px; line-height: 15px; color: var(--danger); white-space: normal; overflow-wrap: anywhere; }
        .index-diag-roots { display: flex; flex-direction: column; gap: 6px; }
        .index-diag-root { display: flex; flex-direction: column; gap: 2px; padding: 8px 10px; border-radius: 10px; border: 1px solid var(--border-soft); background-color: var(--glass-1); min-width: 0; }
        .index-diag-root-head { display: flex; align-items: center; gap: 6px; min-width: 0; flex-wrap: wrap; }
        .index-diag-root-path { font-family: "Cascadia Mono", Consolas, monospace; font-size: 10.5px; font-weight: 700; color: var(--text); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
        .index-diag-badge { flex: none; display: inline-flex; align-items: center; height: 16px; padding: 0 6px; border-radius: 999px; border: 1px solid var(--border); background-color: var(--glass-2); color: var(--text-2); font-size: 9px; line-height: 14px; font-weight: 800; white-space: nowrap; }
        .index-diag-badge.is-usn { color: var(--accent); border-color: var(--accent-border); background-color: var(--accent-soft); }
        .index-diag-root-summary { font-size: 10.5px; line-height: 15px; color: var(--text-2); white-space: normal; overflow-wrap: anywhere; }
        .index-diag-root-detail { font-size: 9.5px; line-height: 14px; color: var(--faint); white-space: normal; overflow-wrap: anywhere; }
        .index-diag-empty { padding: 10px 12px; border-radius: 10px; border: 1px dashed var(--border-soft); background-color: var(--glass-1); font-size: 10.5px; line-height: 16px; color: var(--muted); white-space: normal; }
        .index-diag-note { font-size: 9.5px; line-height: 14px; color: var(--faint); white-space: normal; }
        .solid-mode .quick-search-index-badge, .solid-mode .index-diag-badge { border-radius: 4px; background-color: var(--solid-control); border-color: var(--solid-border); }
        .solid-mode .index-diag-card, .solid-mode .index-diag-root, .solid-mode .index-diag-empty { border-radius: 4px; background-color: var(--solid-control); border-color: var(--solid-border); }
        """;
}
