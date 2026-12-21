import type { Metadata, Viewport } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "SmartTV Controle Remoto",
  description: "Controle remoto PWA para sua SmartTV",
  manifest: "/manifest.json",
  appleWebApp: {
    capable: true,
    statusBarStyle: "black-translucent",
    title: "SmartTV",
  },
  icons: {
    icon: "/icon.svg",
    apple: "/icon.svg",
  },
};

export const viewport: Viewport = {
  width: "device-width",
  initialScale: 1,
  maximumScale: 1,
  userScalable: false,
  viewportFit: "cover",
  themeColor: "#09090b",
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    <html lang="pt-BR" className="dark">
      <head>
        <link rel="dns-prefetch" href="https://smarttv-t25i.onrender.com" />
        <link
          rel="preconnect"
          href="https://smarttv-t25i.onrender.com"
          crossOrigin="anonymous"
        />
      </head>
      <body className="h-[100dvh] overflow-hidden bg-remote-bg text-zinc-100 antialiased">
        {children}
      </body>
    </html>
  );
}
