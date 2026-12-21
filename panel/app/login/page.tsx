"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";
import { saveSession, type Session } from "@/lib/session";

// Faz 1: sahte giriş. Rol e-postadan seçilir; Faz 4'te POST /api/auth/login ile gerçek JWT gelir.
export default function LoginPage() {
  const router = useRouter();
  const [email, setEmail] = useState("operator@fleet.local");
  const [password, setPassword] = useState("");

  function submit(e: React.FormEvent) {
    e.preventDefault();
    const role: Session["role"] = email.startsWith("admin") ? "admin" : email.startsWith("viewer") ? "viewer" : "operator";
    saveSession({ email, role });
    router.push("/fleet");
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
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>
        <button className="w-full rounded bg-sky-700 py-2 font-medium text-white hover:bg-sky-800" type="submit">
          Giriş yap
        </button>
      </form>
    </main>
  );
}
