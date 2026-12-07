window.ptWeb = {
  toggleTheme: () => {
    const html = document.documentElement;
    const next = html.getAttribute("data-theme") === "dark" ? "light" : "dark";
    html.setAttribute("data-theme", next);
    localStorage.setItem("pt_blazor_theme", next);
  },
  downloadText: (filename, content) => {
    const blob = new Blob([content], { type: "text/plain;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = filename;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  },
  startCamera: async (videoId) => {
    const video = document.getElementById(videoId);
    if (!video || !navigator.mediaDevices?.getUserMedia) return false;
    const stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } });
    video.srcObject = stream;
    await video.play();
    window._ptCamStream = stream;
    return true;
  },
  stopCamera: () => {
    if (window._ptCamStream) {
      window._ptCamStream.getTracks().forEach(t => t.stop());
      window._ptCamStream = null;
    }
  }
};
