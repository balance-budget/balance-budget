import { CheckboxButton, CheckboxField } from 'react-aria-components';
import { CheckboxIndicator } from './Checkbox';

/**
 * Compact checkbox for RAC collection selection cells (row select and the
 * select-all header). Rendered with `slot="selection"` so RAC wires the
 * selection state, the indeterminate "some selected" header state, keyboard,
 * and ARIA labelling automatically (ADR-0035).
 */
export function CollectionSelectionCheckbox() {
    return (
        <CheckboxField slot="selection">
            <CheckboxButton className="group flex items-center outline-none data-[disabled]:cursor-not-allowed cursor-pointer">
                {({ isSelected, isIndeterminate }) => (
                    <CheckboxIndicator isSelected={isSelected} isIndeterminate={isIndeterminate} />
                )}
            </CheckboxButton>
        </CheckboxField>
    );
}
