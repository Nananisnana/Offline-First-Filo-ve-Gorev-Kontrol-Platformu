// MVC'deki "View": panel yalnız gösterir ve kullanıcı girdisini controller'lara iletir.
export default function Home() {
  return (
    <main className="mx-auto max-w-3xl p-8">
      <h1 className="text-2xl font-semibold">Filo Kontrol Paneli</h1>
      <p className="mt-2 text-slate-600">İskelet (Faz 0). Filo görünümü Faz 1&apos;de gelir.</p>
    </main>
  );
}
