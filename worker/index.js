const CANONICAL_HOST = "betteronedrive.judekwong.com";

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const host = url.hostname.toLowerCase();

    // 只保留一个可索引地址：HTTP、workers.dev 或其他主机名都 301 到正式域名。
    if (url.protocol === "http:" || host !== CANONICAL_HOST) {
      const target = new URL(url.pathname + url.search, `https://${CANONICAL_HOST}`);
      return Response.redirect(target.toString(), 301);
    }

    return env.ASSETS.fetch(request);
  },
};
