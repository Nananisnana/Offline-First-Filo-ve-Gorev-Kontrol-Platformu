import type { Metadata } from "next";
import NavBar from "@/components/NavBar";
import Providers from "./providers";
import "./globals.css";

export const metadata: Metadata = {
  title: "Filo Kontrol",
  description: "Offline-first filo ve görev kontrol paneli",
};

// MVC'deki "View": panel yalnız gösterir ve kullanıcı girdisini controller'lara iletir; iş kuralı içermez.
export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="tr">
      <body className="min-h-screen">
        <Providers>
          <NavBar />
          {children}
        </Providers>
      </body>
    </html>
  );
}
