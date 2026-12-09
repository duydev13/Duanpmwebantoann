(() => {
    const toggleBtn = document.getElementById('chatToggleBtn');
    const closeBtn = document.getElementById('chatCloseBtn');
    const chatWindow = document.getElementById('chatWindow');
    const chatBody = document.getElementById('chatBody');
    const chatInput = document.getElementById('chatInput');
    const sendBtn = document.getElementById('chatSendBtn');
    const catalogScript = document.getElementById('productsCatalogJson');

    if (!chatWindow || !chatBody || !chatInput) {
        return;
    }

    let productsDb = [];
    if (catalogScript?.textContent) {
        try {
            productsDb = JSON.parse(catalogScript.textContent);
        } catch {
            productsDb = [];
        }
    }

    const toggleChat = () => {
        chatWindow.classList.toggle('d-none');
    };

    const appendBubble = (isUser, parts) => {
        const row = document.createElement('div');
        row.className = `d-flex flex-row ${isUser ? 'justify-content-end' : 'justify-content-start'} mb-3`;

        const bubble = document.createElement('div');
        bubble.className = isUser
            ? 'p-3 border bg-warning rounded-4 shadow-sm text-dark'
            : 'p-3 border bg-white rounded-4 shadow-sm text-dark';

        const p = document.createElement('p');
        p.className = isUser ? 'small mb-0 fw-medium' : 'small mb-0';

        // Sử dụng createTextNode & textContent để chặn triệt để DOM-based & Stored XSS
        parts.forEach((part) => {
            if (typeof part === 'string') {
                p.appendChild(document.createTextNode(part));
            } else if (part && part.strong) {
                const strongEl = document.createElement('strong');
                strongEl.textContent = part.strong;
                p.appendChild(strongEl);
            }
        });

        bubble.appendChild(p);
        row.appendChild(bubble);
        chatBody.appendChild(row);
        chatBody.scrollTop = chatBody.scrollHeight;
    };

    const buildListParts = (prefix, items, suffix) => {
        const parts = [prefix];
        items.forEach((item, idx) => {
            if (idx > 0) {
                parts.push(', ');
            }
            parts.push({ strong: item.Name || '' });
        });
        parts.push(suffix);
        return parts;
    };

    const getAiResponseParts = (message) => {
        const msg = message.toLowerCase();

        if (msg.includes('xin chào') || msg.includes('chào') || msg.includes('hi')) {
            return ['Chào bạn! Nắng AI có thể giúp bạn tìm món ăn hoặc đồ uống gì hôm nay?'];
        }

        for (const p of productsDb) {
            if (p.Name && msg.includes(p.Name.toLowerCase())) {
                const priceText = Number(p.Price || 0).toLocaleString('vi-VN');
                return [
                    'Món ',
                    { strong: p.Name },
                    ` có giá ${priceText}₫. Đây là món: ${p.Description || ''} Bạn có thể lướt lên phần Thực đơn để thêm vào giỏ hàng nhé!`
                ];
            }
        }

        if (msg.includes('trà') || msg.includes('matcha')) {
            const teas = productsDb.filter((p) => (p.Name || '').toLowerCase().includes('trà') || (p.Name || '').toLowerCase().includes('matcha'));
            return teas.length > 0
                ? buildListParts('Bên mình có các món: ', teas, '. Bạn thích món nào?')
                : ['Dạ tạm thời Nắng hết trà mất rồi ạ.'];
        }

        if (msg.includes('cà phê') || msg.includes('cafe') || msg.includes('coffee') || msg.includes('bạc xỉu')) {
            const coffees = productsDb.filter((p) => {
                const name = (p.Name || '').toLowerCase();
                return name.includes('cà phê') || name.includes('espresso') || name.includes('bạc xỉu') || name.includes('brew');
            });
            return buildListParts('Danh sách cà phê của Nắng gồm có: ', coffees, '. Đều rất xuất sắc ạ!');
        }

        if (msg.includes('bánh') || msg.includes('croissant')) {
            const cakes = productsDb.filter((p) => (p.Name || '').toLowerCase().includes('bánh'));
            return cakes.length > 0
                ? buildListParts('Nắng đang có món ', cakes, ' nhâm nhi cùng nước rất tuyệt nhé.')
                : ['Dạ Nắng chưa có bánh ạ.'];
        }

        if (msg.includes('menu') || msg.includes('thực đơn') || msg.includes('có món gì')) {
            return [`Nắng hiện có ${productsDb.length} món hấp dẫn. Bạn có thể hỏi mình về Trà, Cà Phê hoặc Bánh ngọt nhé!`];
        }

        if (msg.includes('giá') || msg.includes('bao nhiêu')) {
            return ['Bạn muốn hỏi giá của Trà, Cà phê hay Bánh ạ? Hoặc bạn gõ tên món cụ thể (ví dụ: Trà đào, Bạc xỉu) để mình báo giá nhé!'];
        }

        return ["Dạ Nắng AI chưa hiểu ý bạn lắm. Bạn thử hỏi về 'Cà phê', 'Trà', 'Bánh' hoặc gõ 'Thực đơn' xem sao nhé!"];
    };

    const sendMessage = () => {
        const message = chatInput.value.trim();
        if (!message) {
            return;
        }

        appendBubble(true, [message]);
        chatInput.value = '';

        setTimeout(() => {
            appendBubble(false, getAiResponseParts(message));
        }, 450);
    };

    toggleBtn?.addEventListener('click', toggleChat);
    closeBtn?.addEventListener('click', toggleChat);
    sendBtn?.addEventListener('click', sendMessage);
    chatInput.addEventListener('keydown', (event) => {
        if (event.key === 'Enter') {
            event.preventDefault();
            sendMessage();
        }
    });
})();
