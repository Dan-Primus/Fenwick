import createClient from "openapi-fetch";
import type { paths } from "./generated/api.js";

// Re-export the spec-derived types so the web app never hand-writes the API contract.
export type { paths, components } from "./generated/api.js";

/**
 * A typed Fenwick API client. The types come entirely from the C# OpenAPI spec
 * (regenerate with `npm run gen:api` after the API changes), so the tier boundary stays honest.
 */
export function createFenwickClient(baseUrl: string) {
  return createClient<paths>({ baseUrl });
}

export type FenwickClient = ReturnType<typeof createFenwickClient>;
