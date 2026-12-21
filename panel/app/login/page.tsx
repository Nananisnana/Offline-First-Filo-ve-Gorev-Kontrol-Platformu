"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { ApiError, login } from "@/lib/api";
import { saveSession } from "@/lib/session";

/** Gerçek giriş (FR-01): POST /api/auth/login → JWT. Rol sunucudan gelir. */
export default function LoginPage() {
  const router = useRouter();
  const [email, setEmail] = useState("operator@fleet.local");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      saveSession(await login(email, password));
      router.push("/fleet");
    } catch (err) {
      setError(
        err instanceof ApiError && err.status === 401
          ? "E-posta ya da parola hatalı"
          : `Sunucuya ulaşılamadı: ${String(err)}`,
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="mx-auto mt-24 max-w-sm rounded-lg border border-slate-200 bg-white p-6 shadow-sm">
      <h1 className="text-xl font-semibold">Filo Kontrol — Giriş</h1>
      <form onSubmit={submit} className="mt-4 space-y-3">
        <label className="block text-sm">
          E-posta
          <input
            className="mt-1 w-full rounded border border-slate-300 px-2 py-1"
            type="email"
            autoComplete="username"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            required
          />
        </label>
        <label className="block text-sm">
          Parola
          <input
            className="mt-1 w-full rounded border border-slate-300 px-2 py-1"
            type="password"
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            required
          />
        </label>
        {error && (
          <p role="alert" className="rounded bg-rose-50 px-2 py-1 text-sm text-rose-800">
            {error}
          </p>
        )}
        <button
          className="w-full rounded bg-sky-700 py-2 font-medium text-white hover:bg-sky-800 disabled:opacity-50"
          type="submit"
          disabled={busy}
        >
          {busy ? "Giriş yapılıyor…" : "Giriş yap"}
        </button>
      </form>
      <p className="mt-4 text-xs text-slate-500">
        Kullanıcılar: admin@, operator@, viewer@fleet.local. Parolalar sunucunun <code>.env</code> dosyasında.
      </p>
    </main>
  );
}
