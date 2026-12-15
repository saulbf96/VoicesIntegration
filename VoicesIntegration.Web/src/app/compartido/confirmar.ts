import { Component, inject } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { firstValueFrom } from 'rxjs';

export interface DatosConfirmar {
  titulo: string;
  texto: string;
  ok: string;
  cancelar?: string;
  peligro?: boolean;
}

// Diálogo de "¿Seguro?" con Material. Devuelve true si confirmó.
@Component({
  selector: 'app-confirmar',
  imports: [MatDialogModule],
  template: `
    <h2 mat-dialog-title>{{ d.titulo }}</h2>
    <mat-dialog-content><p class="texto">{{ d.texto }}</p></mat-dialog-content>
    <mat-dialog-actions align="end">
      <button type="button" class="btn btn-outline btn-sm" [mat-dialog-close]="false">{{ d.cancelar ?? 'Cancelar' }}</button>
      <button type="button" class="btn btn-sm" [class.btn-danger]="d.peligro" [class.btn-primary]="!d.peligro" [mat-dialog-close]="true" cdkFocusInitial>{{ d.ok }}</button>
    </mat-dialog-actions>
  `,
  styles: `.texto { margin: 0; color: var(--c-texto-2); line-height: 1.5; }`,
})
export class ConfirmarDialogo {
  protected readonly d = inject<DatosConfirmar>(MAT_DIALOG_DATA);
  readonly ref = inject(MatDialogRef<ConfirmarDialogo, boolean>);
}

export async function confirmar(dialog: MatDialog, datos: DatosConfirmar): Promise<boolean> {
  const ref = dialog.open<ConfirmarDialogo, DatosConfirmar, boolean>(ConfirmarDialogo, { data: datos, width: '440px', maxWidth: 'calc(100vw - 32px)', autoFocus: 'dialog' });
  return (await firstValueFrom(ref.afterClosed())) === true;
}
