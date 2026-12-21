import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  // Üretim imajı için kendi kendine yeten çıktı (Dockerfile bunu kopyalar)
  output: "standalone",
  reactStrictMode: true,
};

export default nextConfig;
