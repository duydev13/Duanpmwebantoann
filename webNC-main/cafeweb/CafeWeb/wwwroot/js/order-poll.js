(() => {
    const host = document.querySelector('[data-order-poll-url]');
    const pollUrl = host?.dataset.orderPollUrl;
    if (!pollUrl) {
        return;
    }

    const timer = setInterval(async () => {
        try {
            const res = await fetch(pollUrl, { credentials: 'same-origin' });
            if (!res.ok) {
                return;
            }
            const data = await res.json();
            if (data.isPaid) {
                clearInterval(timer);
                window.location.reload();
            }
        } catch {
            // Bỏ qua lỗi mạng tạm thời
        }
    }, 3000);
})();
