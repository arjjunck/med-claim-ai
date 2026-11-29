import type { Metadata } from "next";
import "../src/index.css";

export const metadata: Metadata = {
  title: "MediClaim AI",
  description: "Medical policy assistant and claim compliance review",
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}
