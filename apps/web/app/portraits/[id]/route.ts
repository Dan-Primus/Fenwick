// Same-origin proxy for approved portraits, so the browser never calls the C# API directly.
// The API's /api/images/{id} is the fail-closed serve path: it returns bytes only for an approved asset.

const API_BASE_URL = process.env.FENWICK_API_BASE_URL ?? "http://localhost:5087";
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export async function GET(_request: Request, { params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  if (!GUID.test(id)) {
    return new Response("Not found", { status: 404 });
  }

  const res = await fetch(`${API_BASE_URL}/api/images/${id}`, { cache: "no-store" });
  if (!res.ok) {
    return new Response("Not found", { status: 404 });
  }

  return new Response(res.body, {
    headers: {
      "content-type": res.headers.get("content-type") ?? "image/png",
      // Approved assets are immutable once promoted, so the browser may cache them.
      "cache-control": "private, max-age=86400",
    },
  });
}
