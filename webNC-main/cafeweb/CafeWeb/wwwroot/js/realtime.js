(() => {
    if (typeof signalR === 'undefined') {
        return;
    }

    const connection = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/cafe')
        .withAutomaticReconnect()
        .build();

    const onlineCountEl = document.getElementById('realtimeOnlineCount');
    const toastStack = document.getElementById('realtimeToastStack');
    const chatWidget = document.getElementById('cafeChatWidget');
    const chatToggle = document.getElementById('cafeChatToggle');
    const chatClose = document.getElementById('cafeChatClose');
    const chatUnreadBadge = document.getElementById('cafeChatUnread');
    const chatMessagesEl = document.getElementById('cafeChatMessages');
    const chatForm = document.getElementById('cafeChatForm');
    const chatInput = document.getElementById('cafeChatInput');
    const defaultUserName = chatWidget?.dataset.userName || '';

    let unreadCount = 0;

    const getStatusBadgeClass = (status) => {
        const text = (status || '').toLowerCase();
        if (text.includes('hoàn thành') || text.includes('đã thanh toán')) {
            return 'bg-success';
        }
        if (text.includes('hủy') || text.includes('thất bại') || text.includes('không hợp lệ')) {
            return 'bg-danger';
        }
        if (text.includes('pha chế') || text.includes('giao')) {
            return 'bg-primary';
        }
        if (text.includes('chờ thanh toán')) {
            return 'bg-warning text-dark';
        }
        return 'bg-secondary';
    };

    const showToast = (title, message) => {
        if (!toastStack) {
            return;
        }

        const toast = document.createElement('div');
        toast.className = 'rt-toast';

        const titleEl = document.createElement('div');
        titleEl.className = 'rt-toast__title';
        titleEl.textContent = title;

        const bodyEl = document.createElement('div');
        bodyEl.className = 'rt-toast__body';
        bodyEl.textContent = message;

        toast.appendChild(titleEl);
        toast.appendChild(bodyEl);
        toastStack.appendChild(toast);

        requestAnimationFrame(() => toast.classList.add('is-visible'));

        setTimeout(() => {
            toast.classList.remove('is-visible');
            setTimeout(() => toast.remove(), 260);
        }, 4800);
    };

    const appendChatMessage = (msg, isHistory = false) => {
        if (!chatMessagesEl) {
            return;
        }

        const emptyHint = chatMessagesEl.querySelector('.chat-empty-hint');
        if (emptyHint) {
            emptyHint.remove();
        }

        const isStaff = (msg.senderRole || '').toLowerCase().includes('nhân viên');
        const bubble = document.createElement('div');
        bubble.className = `chat-bubble ${isStaff ? 'chat-bubble--staff' : 'chat-bubble--customer'}`;

        const meta = document.createElement('div');
        meta.className = 'chat-bubble__meta';

        const nameSpan = document.createElement('strong');
        nameSpan.textContent = msg.senderName || 'Khách';

        const roleSpan = document.createElement('span');
        roleSpan.className = 'chat-bubble__role';
        roleSpan.textContent = msg.senderRole || 'Khách hàng';

        const timeSpan = document.createElement('span');
        timeSpan.className = 'chat-bubble__time';
        timeSpan.textContent = msg.sentAt || '';

        meta.appendChild(nameSpan);
        meta.appendChild(roleSpan);
        meta.appendChild(timeSpan);

        const textEl = document.createElement('div');
        textEl.className = 'chat-bubble__text';
        textEl.textContent = msg.message || '';

        bubble.appendChild(meta);
        bubble.appendChild(textEl);
        chatMessagesEl.appendChild(bubble);
        chatMessagesEl.scrollTop = chatMessagesEl.scrollHeight;

        if (!isHistory && chatWidget && !chatWidget.classList.contains('is-open')) {
            unreadCount += 1;
            if (chatUnreadBadge) {
                chatUnreadBadge.textContent = unreadCount > 9 ? '9+' : String(unreadCount);
                chatUnreadBadge.hidden = false;
            }
        }
    };

    const updateOrderStatusInDom = (payload) => {
        const orderId = payload.orderId;
        const badgeClass = getStatusBadgeClass(payload.status);

        document.querySelectorAll(`[data-order-status="${orderId}"]`).forEach((el) => {
            el.className = `badge ${badgeClass}`;
            if (el.dataset.badgeSize === 'lg') {
                el.classList.add('fs-6', 'px-3', 'py-2', 'rounded-pill');
            }
            el.textContent = payload.status;
            el.classList.add('rt-flash');
            setTimeout(() => el.classList.remove('rt-flash'), 900);
        });

        document.querySelectorAll(`[data-order-status-text="${orderId}"]`).forEach((el) => {
            el.textContent = payload.status;
        });

        if (payload.transactionNo) {
            document.querySelectorAll(`[data-order-txn="${orderId}"]`).forEach((el) => {
                el.textContent = payload.transactionNo;
            });
        }
    };

    const prependBaristaOrderRow = (order) => {
        const tbody = document.getElementById('baristaOrdersBody');
        if (!tbody) {
            return;
        }

        if (tbody.querySelector(`tr[data-order-row="${order.orderId}"]`)) {
            return;
        }

        const emptyRow = document.getElementById('baristaEmptyRow');
        if (emptyRow) {
            emptyRow.remove();
        }

        const statuses = ['Đang xử lý', 'Đang pha chế', 'Đang giao', 'Hoàn thành', 'Đã hủy'];
        const tr = document.createElement('tr');
        tr.dataset.orderRow = String(order.orderId);
        tr.className = 'rt-row-new';

        const tdId = document.createElement('td');
        tdId.className = 'fw-bold';
        tdId.textContent = `#${order.orderId}`;

        const tdCustomer = document.createElement('td');
        const nameDiv = document.createElement('div');
        nameDiv.className = 'fw-semibold';
        nameDiv.textContent = order.customerName;
        const dateDiv = document.createElement('div');
        dateDiv.className = 'small text-muted';
        dateDiv.textContent = order.createdAt;
        tdCustomer.appendChild(nameDiv);
        tdCustomer.appendChild(dateDiv);

        const tdEmail = document.createElement('td');
        tdEmail.className = 'small text-muted';
        tdEmail.textContent = order.userEmail || '(Chưa gắn email)';

        const tdPay = document.createElement('td');
        tdPay.textContent = order.paymentMethod;

        const tdTotal = document.createElement('td');
        tdTotal.className = 'text-warning fw-bold';
        tdTotal.textContent = `${Number(order.total || 0).toLocaleString('vi-VN')} ₫`;

        const tdStatus = document.createElement('td');
        const badge = document.createElement('span');
        badge.className = `badge ${getStatusBadgeClass(order.status)}`;
        badge.dataset.orderStatus = String(order.orderId);
        badge.textContent = order.status;
        tdStatus.appendChild(badge);

        const tdActions = document.createElement('td');
        const btnWrap = document.createElement('div');
        btnWrap.className = 'd-flex flex-wrap gap-1';
        statuses.forEach((st) => {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'btn btn-sm btn-outline-dark rounded-pill js-update-status';
            btn.dataset.orderId = String(order.orderId);
            btn.dataset.status = st;
            btn.textContent = st;
            btnWrap.appendChild(btn);
        });
        tdActions.appendChild(btnWrap);

        tr.append(tdId, tdCustomer, tdEmail, tdPay, tdTotal, tdStatus, tdActions);
        tbody.prepend(tr);
    };

    connection.on('OnlineCountChanged', (count) => {
        if (onlineCountEl) {
            onlineCountEl.textContent = String(count);
        }
    });

    connection.on('ChatHistory', (messages) => {
        if (!Array.isArray(messages) || !chatMessagesEl) {
            return;
        }
        chatMessagesEl.innerHTML = '';
        if (!messages.length) {
            const hint = document.createElement('div');
            hint.className = 'chat-empty-hint';
            hint.textContent = 'Xin chào! Hãy nhắn tin để trò chuyện trực tiếp với Cà Phê Nắng.';
            chatMessagesEl.appendChild(hint);
            return;
        }
        messages.forEach((m) => appendChatMessage(m, true));
    });

    connection.on('ReceiveChatMessage', (msg) => {
        appendChatMessage(msg, false);
    });

    connection.on('NewOrderAlert', (payload) => {
        if (payload?.message) {
            showToast('Đơn hàng mới (Realtime)', payload.message);
        }
    });

    connection.on('OrderCreated', (order) => {
        prependBaristaOrderRow(order);
    });

    connection.on('OrderStatusUpdated', (payload) => {
        if (!payload) {
            return;
        }
        updateOrderStatusInDom(payload);
        showToast(
            `Cập nhật đơn hàng #${payload.orderId}`,
            `Trạng thái mới: ${payload.status} (${payload.updatedAt || 'vừa xong'})`
        );
    });

    const joinPageRooms = async () => {
        const orderHost = document.querySelector('[data-realtime-order-id]');
        if (orderHost) {
            const orderId = parseInt(orderHost.dataset.realtimeOrderId || '0', 10);
            if (orderId > 0) {
                await connection.invoke('JoinOrderRoom', orderId);
            }
        }

        if (document.querySelector('[data-realtime-barista="true"]')) {
            await connection.invoke('JoinBaristaRoom');
        }
    };

    connection.onreconnected(() => {
        joinPageRooms().catch(() => {});
    });

    connection.start()
        .then(() => joinPageRooms())
        .catch((err) => console.warn('SignalR connection error:', err));

    // Floating chat open/close
    const openChat = () => {
        if (!chatWidget) return;
        chatWidget.classList.add('is-open');
        unreadCount = 0;
        if (chatUnreadBadge) {
            chatUnreadBadge.hidden = true;
        }
        if (chatMessagesEl) {
            chatMessagesEl.scrollTop = chatMessagesEl.scrollHeight;
        }
        chatInput?.focus();
    };

    chatToggle?.addEventListener('click', () => {
        if (!chatWidget) return;
        if (chatWidget.classList.contains('is-open')) {
            chatWidget.classList.remove('is-open');
        } else {
            openChat();
        }
    });

    chatClose?.addEventListener('click', () => {
        chatWidget?.classList.remove('is-open');
    });

    chatForm?.addEventListener('submit', async (e) => {
        e.preventDefault();
        const text = (chatInput?.value || '').trim();
        if (!text) return;

        try {
            await connection.invoke('SendChatMessage', defaultUserName, '', text);
            if (chatInput) {
                chatInput.value = '';
            }
        } catch (err) {
            console.warn('SendChatMessage error:', err);
        }
    });

    // Barista quick status update buttons (delegated so dynamically added rows also work)
    document.addEventListener('click', async (e) => {
        const btn = e.target.closest('.js-update-status');
        if (!btn) return;

        const orderId = btn.dataset.orderId;
        const status = btn.dataset.status;
        const tokenInput = document.querySelector('#baristaAntiForgery input[name="__RequestVerificationToken"]');
        const token = tokenInput?.value || '';

        btn.disabled = true;
        try {
            const body = new URLSearchParams({
                orderId: orderId || '',
                status: status || '',
                __RequestVerificationToken: token
            });
            const res = await fetch('/Orders/UpdateStatus', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8',
                    'X-Requested-With': 'XMLHttpRequest'
                },
                body: body.toString()
            });
            if (!res.ok) {
                showToast('Lỗi cập nhật', 'Không thể cập nhật trạng thái đơn hàng.');
            }
        } catch {
            showToast('Lỗi kết nối', 'Không thể gửi yêu cầu cập nhật trạng thái.');
        } finally {
            btn.disabled = false;
        }
    });
})();
