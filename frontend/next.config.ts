import type { NextConfig } from "next";

const config: NextConfig = {
  // Self-contained server bundle for the Docker image (node server.js).
  output: "standalone",
  // Hide the framework banner; headers are set by the proxy handlers for /api and /agent.
  poweredByHeader: false,
};

export default config;
