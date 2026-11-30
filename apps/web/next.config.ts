import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  // The shared client is published as TypeScript source (spec-derived types + a thin client),
  // so Next must transpile it rather than expect a prebuilt package.
  transpilePackages: ["@fenwick/shared"],
};

export default nextConfig;
