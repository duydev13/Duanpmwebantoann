(() => {
    const radios = document.querySelectorAll('input[name="PaymentMethod"]');
    const vnPayPanel = document.getElementById('vnPayPanel');
    const submitBtn = document.getElementById('checkoutSubmitBtn');
    if (!radios.length) {
        return;
    }

    const syncPaymentUi = () => {
        let selected = '';
        radios.forEach((radio) => {
            const card = radio.closest('.payment-option');
            if (card) {
                card.classList.toggle('is-selected', radio.checked);
            }
            if (radio.checked) {
                selected = radio.value;
            }
        });

        const isVnPay = selected === 'VNPay';
        if (vnPayPanel) {
            vnPayPanel.style.display = isVnPay ? 'block' : 'none';
            vnPayPanel.classList.toggle('transfer-card--active', isVnPay);
        }
        if (submitBtn) {
            submitBtn.textContent = isVnPay ? 'Thanh toán qua VNPay' : 'Xác nhận đặt hàng';
        }
    };

    radios.forEach((radio) => radio.addEventListener('change', syncPaymentUi));
    syncPaymentUi();

    const form = submitBtn?.closest('form');
    if (form && submitBtn) {
        form.addEventListener('submit', () => {
            const selected = document.querySelector('input[name="PaymentMethod"]:checked')?.value;
            if (selected === 'VNPay' && (!window.jQuery || window.jQuery(form).valid())) {
                submitBtn.disabled = true;
                submitBtn.textContent = 'Đang chuyển sang VNPay...';
            }
        });
    }
})();
