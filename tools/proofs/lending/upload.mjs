// LR: multipart upload of the signed pledge. The proof uploads the API's own pledge PDF (a real PDF, so the magic-byte
// check passes) - the stand-in for the printed, signed and scanned «إقرار».
const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';

export async function download(token, path) {
  const r = await fetch(`${BASE}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  return { status: r.status, type: r.headers.get('content-type'), disposition: r.headers.get('content-disposition'), body: Buffer.from(await r.arrayBuffer()) };
}

export async function uploadPledge(token, lendingId) {
  const pdf = await download(token, `/api/inventory/lendings/${lendingId}/pledge.pdf`);
  if (pdf.status !== 200 || pdf.body.subarray(0, 4).toString() !== '%PDF') throw new Error(`pledge.pdf -> ${pdf.status}`);
  const form = new FormData();
  form.append('file', new Blob([pdf.body], { type: 'application/pdf' }), 'pledge-signed.pdf');
  const r = await fetch(`${BASE}/api/inventory/lendings/${lendingId}/attachments?kind=Pledge`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
  if (r.status !== 200) throw new Error(`pledge upload -> ${r.status} ${await r.text()}`);
  return (await r.json()).id;
}
