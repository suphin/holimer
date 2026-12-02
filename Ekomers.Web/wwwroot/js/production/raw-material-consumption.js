(function () {
    'use strict';
    function start() {
        var form = document.getElementById('rawMaterialConsumptionForm');
        var body = document.getElementById('sarfLines');
        if (!form || !body || form.dataset.pickerReady) return;
        form.dataset.pickerReady = 'true';
        var jq = window.jQuery;
        var hasSelect2 = jq && jq.fn && typeof jq.fn.select2 === 'function';
        var template = document.getElementById('sarfLineTemplate');
        var allLots = Array.from(template.content.querySelector('.sarf-lot').options);
        var lotsByMaterial = new Map();
        allLots.forEach(function (option) {
            var materialId = option.dataset.materialId;
            if (!materialId) return;
            if (!lotsByMaterial.has(materialId)) lotsByMaterial.set(materialId, []);
            lotsByMaterial.get(materialId).push(option);
        });

        function fold(text) {
            return String(text || '').toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/ı/g, 'i');
        }
        function matcher(params, data) {
            var words = fold(params.term).trim().split(/\s+/).filter(Boolean);
            return words.every(function (word) { return fold(data.text).indexOf(word) !== -1; }) ? data : null;
        }
        function refresh(select) {
            var row = select.closest('.sarf-row');
            var option = select.options[select.selectedIndex];
            row.querySelector('.sarf-info').textContent = !option || !option.value ? 'Lot seçiniz' :
                option.dataset.unavailable ? 'Bu lot artık kullanılamıyor; başka lot seçiniz.' :
                option.dataset.available + ' ' + option.dataset.unit;
            row.querySelector('.sarf-quantity').setAttribute('aria-label', 'Sarf miktarı' +
                (option && option.value && option.dataset.unit ? ' (' + option.dataset.unit + ')' : ''));
        }
        function destroy(select) {
            if (hasSelect2 && jq(select).data('select2')) jq(select).select2('destroy');
        }
        function syncPicker(select) {
            if (hasSelect2 && jq(select).data('select2')) jq(select).trigger('change.select2');
        }
        function filterLots(select, materialId, selectedLotId) {
            var options = document.createDocumentFragment();
            options.appendChild(allLots[0].cloneNode(true));
            var matchingLots = materialId ? lotsByMaterial.get(materialId) || [] : allLots.slice(1);
            matchingLots.forEach(function (option) { options.appendChild(option.cloneNode(true)); });
            select.replaceChildren(options);
            select.value = selectedLotId || '';
            syncPicker(select);
        }
        function prepareMaterialPicker(row, material, lot) {
            if (!row.querySelector('.sarf-material-picker').hidden) return;
            lotsByMaterial.forEach(function (options, materialId) {
                material.add(new Option(options[0].dataset.materialLabel, materialId));
            });
            var selected = lot.options[lot.selectedIndex];
            if (selected && lotsByMaterial.has(selected.dataset.materialId)) {
                material.value = selected.dataset.materialId;
                filterLots(lot, material.value, selected.value);
            }
            row.querySelector('.sarf-material-picker').hidden = false;
        }
        function initialize(select) {
            if (hasSelect2 && !jq(select).data('select2')) {
                jq(select).select2({
                    width: '100%', placeholder: select.dataset.placeholder, allowClear: true,
                    minimumResultsForSearch: 0, matcher: matcher,
                    language: {
                        noResults: function () {
                            return select.matches('.sarf-material') ? 'Eşleşen malzeme bulunamadı.' : 'Eşleşen lot bulunamadı.';
                        },
                        searching: function () { return 'Aranıyor…'; }
                    }
                });
            }

        }
        function reindex() {
            body.querySelectorAll('.sarf-row').forEach(function (row, index) {
                var lot = row.querySelector('.sarf-lot');
                var material = row.querySelector('.sarf-material');
                var lotId = 'Lines_' + index + '__StockLotId';
                var materialId = 'sarf-material-' + index;
                if (lot.id !== lotId) destroy(lot);
                if (material.id !== materialId) destroy(material);
                material.id = materialId;
                // Only original controls: never rename Select2's generated search field.
                row.querySelectorAll('select[name], input[name]').forEach(function (control) {
                    control.name = control.name.replace(/Lines\[[^\]]+\]/, 'Lines[' + index + ']');
                    control.id = control.name.replace(/\[/g, '_').replace(/\]\./g, '__').replace(/\./g, '_');
                });
                prepareMaterialPicker(row, material, lot);
                initialize(material);
                initialize(lot);
                refresh(lot);
            });
        }
        function onSelectionChange(event) {
            var select = event.target;
            if (!select.matches('.sarf-material, .sarf-lot')) return;
            var row = select.closest('.sarf-row');
            var material = row.querySelector('.sarf-material');
            var lot = row.querySelector('.sarf-lot');
            if (select === material) {
                filterLots(lot, material.value);
            } else {
                var selected = lot.options[lot.selectedIndex];
                var materialId = selected && selected.dataset.materialId;
                if (lotsByMaterial.has(materialId) && material.value !== materialId) {
                    material.value = materialId;
                    syncPicker(material);
                    filterLots(lot, materialId, selected.value);
                }
            }
            refresh(lot);
        }
        // Select2 raises jQuery change events; native selects also bubble through this handler.
        if (jq) jq(body).on('change.rawMaterialConsumption', '.sarf-material, .sarf-lot', onSelectionChange);
        else body.addEventListener('change', onSelectionChange);
        body.addEventListener('click', function (event) {
            var button = event.target.closest('.sarf-remove');
            if (!button) return;
            var row = button.closest('.sarf-row');
            row.querySelectorAll('.sarf-material, .sarf-lot').forEach(destroy);
            row.remove(); reindex();
        });
        document.getElementById('addSarfLine').addEventListener('click', function () {
            if (body.querySelectorAll('.sarf-row').length >= 100) { window.alert('En fazla 100 satır eklenebilir.'); return; }
            body.appendChild(template.content.cloneNode(true));
            reindex();
        });
        reindex();
        var warehouse = document.getElementById('warehouseFilter');
        warehouse.value = form.querySelector('input[name="WarehouseId"]').value;
        if (hasSelect2) jq(warehouse).select2({ width: '100%', placeholder: 'Depo seçiniz', allowClear: true, matcher: matcher });
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, { once: true });
    else start();
})();
