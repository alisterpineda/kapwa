// The AppHost gives this process the API's address as services__api__<scheme>__<index>.
const target =
  process.env["services__api__https__0"] ?? process.env["services__api__http__0"];

if (!target) {
  throw new Error(
    "No API address: set services__api__https__0 or services__api__http__0, or start the web app from the AppHost.",
  );
}

module.exports = [
  {
    context: ["/api", "/signin-oidc", "/signout-callback-oidc", "/manifest.webmanifest"],
    target,
    secure: false,
    changeOrigin: true,
    // The live hub's connection is a WebSocket.
    ws: true,
  },
];
