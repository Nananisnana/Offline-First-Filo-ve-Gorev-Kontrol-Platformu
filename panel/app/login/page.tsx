"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { ApiError, login } from "@/lib/api";
import { saveSession } from "@/lib/session";
import { BrandMark } from "@/components/NavBar";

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
    <main className="relative flex min-h-screen items-center justify-center overflow-hidden px-6">
      {/* Arka plan: ince ızgara + vurgu ışığı */}
      <div
        aria-hidden
        className="pointer-events-none absolute inset-0 bg-[linear-gradient(to_right,rgb(148_163_184/0.06)_1px,transparent_1px),linear-gradient(to_bottom,rgb(148_163_184/0.06)_1px,transparent_1px)] bg-[size:48px_48px] [mask-image:radial-gradient(ellipse_at_center,black_30%,transparent_75%)]"
      />
      <div aria-hidden className="pointer-events-none absolute -top-40 h-96 w-96 rounded-full bg-sky-500/20 blur-3xl" />

      <div className="relative grid w-full max-w-4xl items-center gap-12 md:grid-cols-2">
        <section className="hidden md:block">
          <div className="flex items-center gap-3">
            <BrandMark size={40} />
            <span className="text-lg font-semibold text-white">Filo Kontrol</span>
          </div>
          <h1 className="mt-8 text-3xl leading-tight font-semibold tracking-tight text-white">
            Bağlantı kesilse de
            <br />
            <span className="bg-linear-to-r from-sky-300 to-indigo-300 bg-clip-text text-transparent">
              veri kaybolmaz.
            </span>
          </h1>
          <p className="mt-4 max-w-sm text-sm leading-relaxed text-slate-400">
            Otonom araç filoları için offline-first izleme, görev yönetimi ve alarm platformu. Araç çevrimdışıyken
            örneklemeye devam eder; bağlanınca veri kayıpsız ve kopyasız aktarılır.
          </p>
          <ul className="mt-6 space-y-2 text-sm text-slate-300">
            {["Canlı telemetri ve havuz planı", "Olay kaydından görev tekrar oynatma", "Araçta değerlendirilen kurallar"].map(
              (t) => (
                <li key={t} className="flex items-center gap-2">
                  <span className="h-1.5 w-1.5 rounded-full bg-sky-400" /> {t}
                </li>
              ),
            )}
          </ul>
        </section>

        <section className="card mx-auto w-full max-w-sm p-8">
          <div className="mb-6 flex items-center gap-3 md:hidden">
            <BrandMark />
            <span className="font-semibold text-white">Filo Kontrol</span>
          </div>
          <h2 className="text-xl font-semibold tracking-tight text-white">Giriş yap</h2>
          <p className="mt-1 text-sm text-slate-400">Devam etmek için hesabınızla oturum açın.</p>
          <form onSubmit={submit} className="mt-6 space-y-4">
            <label className="block text-xs font-medium text-slate-300">
              E-posta
              <input
                className="mt-1.5 w-full border px-3 py-2 text-sm"
                type="email"
                autoComplete="username"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                required
              />
            </label>
            <label className="block text-xs font-medium text-slate-300">
              Parola
              <input
                className="mt-1.5 w-full border px-3 py-2 text-sm"
                type="password"
                autoComplete="current-password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                required
              />
            </label>
            {error && (
              <p
                role="alert"
                className="rounded-md border border-rose-500/30 bg-rose-500/10 px-3 py-2 text-sm text-rose-300"
              >
                {error}
              </p>
            )}
            <button
              className="w-full rounded-md bg-sky-500 py-2.5 text-sm font-semibold text-slate-950 shadow-lg shadow-sky-500/20 hover:bg-sky-400 disabled:opacity-50"
              type="submit"
              disabled={busy}
            >
              {busy ? "Giriş yapılıyor…" : "Giriş yap"}
            </button>
          </form>
          <p className="mt-6 border-t border-slate-800 pt-4 text-xs leading-relaxed text-slate-500">
            Kullanıcılar: admin@, operator@, viewer@fleet.local. Parolalar sunucunun <code>.env</code> dosyasında.
          </p>
        </section>
      </div>
    </main>
  );
}
