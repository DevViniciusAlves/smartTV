import type { Config } from "tailwindcss";

const config: Config = {
  content: [
    "./src/pages/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/components/**/*.{js,ts,jsx,tsx,mdx}",
    "./src/app/**/*.{js,ts,jsx,tsx,mdx}",
  ],
  theme: {
    extend: {
      colors: {
        remote: {
          bg: "#09090b",
          surface: "#141418",
          elevated: "#1e1e24",
          border: "#27272f",
        },
      },
      boxShadow: {
        tactile: "0 4px 12px rgba(0, 0, 0, 0.55), inset 0 1px 0 rgba(255, 255, 255, 0.08)",
        "tactile-pressed": "inset 0 2px 6px rgba(0, 0, 0, 0.7)",
      },
    },
  },
  plugins: [],
};

export default config;
