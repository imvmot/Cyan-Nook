// UrlImage.jslib
// URL の画像（MJPEG ストリーム）をブラウザの <img> 要素で受け取り、
// canvas 経由でピクセルを Unity テクスチャへ渡す（ScreenCapture.jslib と同じ受け渡し方式）。
//
// 別サイトの画像を canvas から読むには、相手が CORS で許可している必要がある
// （許可が無いと getImageData が失敗する）。Cyan-Nook では自前の nginx で中継して
// CORS ヘッダを付ける運用を前提にする（examples/feed-server 参照）。
//
// 複数の表示面（WebCam / 画面共有）から同時に使えるよう、id ごとに状態を持つ。

mergeInto(LibraryManager.library, {

    $UrlImageState: {
        items: {}
    },

    UrlImage_Start__deps: ['$UrlImageState', 'UrlImage_Stop'],
    UrlImage_Stop__deps: ['$UrlImageState'],
    UrlImage_UpdateBuffer__deps: ['$UrlImageState'],
    UrlImage_GetStatus__deps: ['$UrlImageState'],
    UrlImage_GetWidth__deps: ['$UrlImageState'],
    UrlImage_GetHeight__deps: ['$UrlImageState'],
    UrlImage_GetBufferPtr__deps: ['$UrlImageState'],
    UrlImage_GetBufferSize__deps: ['$UrlImageState'],

    /**
     * 受信を開始する（同じ id が動いていれば止めてから始める）
     * @param {number} id - 呼び出し側ごとの識別子
     * @param {string} urlPtr - 画像の URL
     * @param {number} maxWidth / maxHeight - Unity へ渡す解像度の上限（縦横比を保って縮小）
     */
    UrlImage_Start: function(id, urlPtr, maxWidth, maxHeight) {
        var url = UTF8ToString(urlPtr);
        var items = UrlImageState.items;

        if (items[id]) {
            _UrlImage_Stop(id);
        }

        var img = new Image();
        img.crossOrigin = 'anonymous';
        img.style.display = 'none';
        // DOM に付けておく（付けていない img で MJPEG のフレーム更新が止まるブラウザへの保険）
        document.body.appendChild(img);

        var canvas = document.createElement('canvas');
        var item = {
            img: img,
            canvas: canvas,
            ctx: canvas.getContext('2d', { willReadFrequently: true }),
            maxWidth: maxWidth,
            maxHeight: maxHeight,
            width: 0,
            height: 0,
            bufferPtr: 0,
            bufferSize: 0,
            status: 0,  // 0=受信待ち, 1=受信中, -1=エラー(取得失敗), -2=エラー(CORSで読めない)
            retryTimer: 0
        };
        items[id] = item;

        // 取得失敗・ストリーム切断（カメラ側の再起動やネットワーク断）は数秒後に繋ぎ直す。
        // CORS で読めない場合（-2）は繋ぎ直しても直らないので繰り返さない
        var connect = function() {
            if (items[id] !== item) return;
            var sep = url.indexOf('?') >= 0 ? '&' : '?';
            img.src = url + sep + '_cb=' + Date.now();
        };
        var scheduleReconnect = function() {
            if (items[id] !== item || item.status === -2 || item.retryTimer) return;
            item.retryTimer = setTimeout(function() {
                item.retryTimer = 0;
                if (items[id] !== item || item.status === -2) return;
                item.status = 0;
                connect();
            }, 3000);
        };

        img.onerror = function() {
            if (items[id] !== item) return;
            if (item.status !== -2) item.status = -1;
            console.warn('[UrlImage] Failed to load (retry in 3s): ' + url);
            scheduleReconnect();
        };
        // 注: MJPEG はブラウザによってフレームごとに load が発火するため、load では繋ぎ直さない
        // （エラーにならずに止まったストリームは、表示の OFF→ON で繋ぎ直す）

        connect();
        console.log('[UrlImage] Start (' + id + '): ' + url);
    },

    /**
     * 受信を止めてバッファを解放する
     */
    UrlImage_Stop: function(id) {
        var items = UrlImageState.items;
        var item = items[id];
        if (!item) return;

        // src を外すと MJPEG の接続も切れる
        if (item.retryTimer) clearTimeout(item.retryTimer);
        item.img.onerror = null;
        item.img.onload = null;
        item.img.src = '';
        if (item.img.parentNode) item.img.parentNode.removeChild(item.img);
        if (item.bufferPtr) {
            _free(item.bufferPtr);
        }
        delete items[id];
        console.log('[UrlImage] Stop (' + id + ')');
    },

    /**
     * 今表示されている画像を canvas に描いて、ピクセルを内部バッファへ書き込む。
     * 画像の大きさが変わった場合はバッファを作り直す
     * @returns {number} 1=書き込んだ, 0=まだ画像が無い, -1=取得エラー, -2=CORSで読めない
     */
    UrlImage_UpdateBuffer: function(id) {
        var item = UrlImageState.items[id];
        if (!item) return 0;
        if (item.status < 0) return item.status;

        var img = item.img;
        if (!img.complete && img.naturalWidth === 0) return 0;
        if (img.naturalWidth === 0 || img.naturalHeight === 0) return 0;

        var scale = Math.min(item.maxWidth / img.naturalWidth, item.maxHeight / img.naturalHeight, 1.0);
        var w = Math.max(1, Math.floor(img.naturalWidth * scale));
        var h = Math.max(1, Math.floor(img.naturalHeight * scale));

        if (w !== item.width || h !== item.height) {
            item.width = w;
            item.height = h;
            item.canvas.width = w;
            item.canvas.height = h;
            if (item.bufferPtr) _free(item.bufferPtr);
            item.bufferSize = w * h * 4;
            item.bufferPtr = _malloc(item.bufferSize);
        }

        try {
            item.ctx.drawImage(img, 0, 0, w, h);
            var data = item.ctx.getImageData(0, 0, w, h).data;
            HEAPU8.set(data, item.bufferPtr);
        } catch (e) {
            // 別サイトの画像で CORS の許可が無いと、canvas が汚染されて読めない
            item.status = -2;
            console.warn('[UrlImage] Cannot read image pixels (CORS not allowed?): ' + e.message);
            return -2;
        }

        item.status = 1;
        return 1;
    },

    UrlImage_GetStatus: function(id) {
        var item = UrlImageState.items[id];
        return item ? item.status : 0;
    },

    UrlImage_GetWidth: function(id) {
        var item = UrlImageState.items[id];
        return item ? item.width : 0;
    },

    UrlImage_GetHeight: function(id) {
        var item = UrlImageState.items[id];
        return item ? item.height : 0;
    },

    UrlImage_GetBufferPtr: function(id) {
        var item = UrlImageState.items[id];
        return item ? item.bufferPtr : 0;
    },

    UrlImage_GetBufferSize: function(id) {
        var item = UrlImageState.items[id];
        return item ? item.bufferSize : 0;
    }
});
